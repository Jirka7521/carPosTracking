#include "bluetooth/CommandVerifier.h"

#include <cstring>

#include "bluetooth/KnownDevice.h"
#include "cJSON.h"
#include "esp_log.h"
#include "esp_random.h"
#include "mbedtls/base64.h"
#include "mbedtls/sha256.h"

static const char* TAG = "CommandVerifier";

namespace {

// Must match BluetoothCommandDto.CurrentFormatVersion in the API.
constexpr int kFormatVersion = 1;

constexpr std::size_t kNonceBytes  = 16;
constexpr std::size_t kSha256Bytes = 32;

bool decodeBase64(const cJSON* item, std::string& out) {
  if (!cJSON_IsString(item)) {
    return false;
  }
  const unsigned char* text =
      reinterpret_cast<const unsigned char*>(item->valuestring);
  const std::size_t length = strlen(item->valuestring);

  // Four characters carry three bytes.
  out.resize(length / 4 * 3 + 3);
  std::size_t written = 0;
  if (mbedtls_base64_decode(reinterpret_cast<unsigned char*>(&out[0]),
                            out.size(), &written, text, length) != 0) {
    return false;
  }
  out.resize(written);
  return written > 0;
}

bool readType(const char* word, BluetoothCommand::Type& type) {
  // Must match BluetoothCommandNames in the API.
  if (strcmp(word, "bt_scan") == 0) {
    type = BluetoothCommand::Type::Scan;
  } else if (strcmp(word, "bt_pair") == 0) {
    type = BluetoothCommand::Type::Pair;
  } else if (strcmp(word, "bt_confirm") == 0) {
    type = BluetoothCommand::Type::Confirm;
  } else if (strcmp(word, "bt_cancel") == 0) {
    type = BluetoothCommand::Type::Cancel;
  } else if (strcmp(word, "bt_remove") == 0) {
    type = BluetoothCommand::Type::Remove;
  } else {
    return false;
  }
  return true;
}

// A GUID in text form, or nothing: `ref` goes into a fixed-size flash record.
std::string readGuid(const cJSON* root, const char* name) {
  const cJSON* item = cJSON_GetObjectItemCaseSensitive(root, name);
  if (!cJSON_IsString(item) ||
      strlen(item->valuestring) != KnownDevice::kRefSize - 1) {
    return std::string();
  }
  return std::string(item->valuestring);
}

}  // namespace

CommandVerifier::CommandVerifier(const char* publicKeyPem, const char* deviceId)
    : publicKeyPem_(publicKeyPem), deviceId_(deviceId), lastSequence_(0) {
  mbedtls_pk_init(&key_);
}

CommandVerifier::~CommandVerifier() { mbedtls_pk_free(&key_); }

bool CommandVerifier::begin() {
  // The length includes the terminator: that is how mbedTLS tells PEM from DER.
  const int result = mbedtls_pk_parse_public_key(
      &key_, reinterpret_cast<const unsigned char*>(publicKeyPem_),
      strlen(publicKeyPem_) + 1);
  if (result != 0 || !mbedtls_pk_can_do(&key_, MBEDTLS_PK_ECDSA)) {
    ESP_LOGW(TAG, "no usable command key in Config.h (kCommandPublicKeyPem).");
    return false;
  }
  return true;
}

const std::string& CommandVerifier::newNonce() {
  static const char kHex[] = "0123456789abcdef";

  uint8_t bytes[kNonceBytes];
  esp_fill_random(bytes, sizeof(bytes));
  nonce_.clear();
  for (const uint8_t byte : bytes) {
    nonce_.push_back(kHex[byte >> 4]);
    nonce_.push_back(kHex[byte & 0x0F]);
  }
  lastSequence_ = 0;
  return nonce_;
}

bool CommandVerifier::open(const std::string& message,
                           BluetoothCommand&  command) {
  cJSON* root = cJSON_Parse(message.c_str());
  std::string payload;
  std::string signature;
  const bool  complete =
      decodeBase64(cJSON_GetObjectItemCaseSensitive(root, "payload"), payload) &&
      decodeBase64(cJSON_GetObjectItemCaseSensitive(root, "sig"), signature);
  cJSON_Delete(root);

  if (!complete) {
    ESP_LOGW(TAG, "command refused: malformed.");
    return false;
  }
  // Before anything in it is even looked at.
  if (!signatureHolds(payload, signature)) {
    ESP_LOGW(TAG, "command refused: not signed by the server.");
    return false;
  }
  return read(payload, command);
}

bool CommandVerifier::signatureHolds(const std::string& payload,
                                     const std::string& signature) {
  unsigned char hash[kSha256Bytes];
  if (mbedtls_sha256(reinterpret_cast<const unsigned char*>(payload.data()),
                     payload.size(), hash, /*is224=*/0) != 0) {
    return false;
  }
  return mbedtls_pk_verify(
             &key_, MBEDTLS_MD_SHA256, hash, sizeof(hash),
             reinterpret_cast<const unsigned char*>(signature.data()),
             signature.size()) == 0;
}

bool CommandVerifier::read(const std::string& payload,
                           BluetoothCommand&  command) {
  cJSON* root = cJSON_Parse(payload.c_str());
  if (root == nullptr) {
    ESP_LOGW(TAG, "command refused: payload is not JSON.");
    return false;
  }

  bool        ok      = false;
  const char* refusal = nullptr;
  do {
    const cJSON* version = cJSON_GetObjectItemCaseSensitive(root, "v");
    if (!cJSON_IsNumber(version) || version->valueint != kFormatVersion) {
      refusal = "unknown format version";
      break;
    }
    const cJSON* device = cJSON_GetObjectItemCaseSensitive(root, "device");
    if (!cJSON_IsString(device) ||
        strcmp(device->valuestring, deviceId_) != 0) {
      refusal = "for another device";
      break;
    }
    const cJSON* nonce = cJSON_GetObjectItemCaseSensitive(root, "nonce");
    if (nonce_.empty() || !cJSON_IsString(nonce) ||
        nonce_ != nonce->valuestring) {
      // Routine right after a reconnect: it was made for the previous one.
      refusal = "for an earlier connection";
      break;
    }
    // A double holds every whole number up to 2^53, far beyond what the API uses.
    const cJSON* sequence = cJSON_GetObjectItemCaseSensitive(root, "seq");
    if (!cJSON_IsNumber(sequence) || sequence->valuedouble <= lastSequence_) {
      refusal = "seen before";
      break;
    }
    lastSequence_ = sequence->valuedouble;

    const cJSON* name = cJSON_GetObjectItemCaseSensitive(root, "cmd");
    if (!cJSON_IsString(name) || !readType(name->valuestring, command.type)) {
      refusal = "unknown command";
      break;
    }

    const cJSON* candidate =
        cJSON_GetObjectItemCaseSensitive(root, "candidate");
    command.session   = readGuid(root, "session");
    command.ref       = readGuid(root, "ref");
    command.candidate = cJSON_IsNumber(candidate) ? candidate->valueint : -1;
    command.accept =
        cJSON_IsTrue(cJSON_GetObjectItemCaseSensitive(root, "accept"));

    const bool needsRef = command.type == BluetoothCommand::Type::Pair ||
                          command.type == BluetoothCommand::Type::Remove;
    const bool needsSession = command.type != BluetoothCommand::Type::Remove;
    if ((needsRef && command.ref.empty()) ||
        (needsSession && command.session.empty())) {
      refusal = "incomplete";
      break;
    }
    ok = true;
  } while (false);

  if (!ok) {
    ESP_LOGW(TAG, "command refused: %s.", refusal);
  }
  cJSON_Delete(root);
  return ok;
}

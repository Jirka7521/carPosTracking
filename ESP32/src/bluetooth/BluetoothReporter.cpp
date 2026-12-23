#include "bluetooth/BluetoothReporter.h"

#include <cstdio>

#include "esp_log.h"
#include "util/CivilTime.h"

static const char* TAG = "BluetoothReporter";

BluetoothReporter::BluetoothReporter(StatusPublisher& publisher, EventLog& log,
                                     DeviceClock& clock, const char* deviceId)
    : publisher_(publisher), log_(log), clock_(clock), deviceId_(deviceId) {}

void BluetoothReporter::recordSearch(SearchTrigger                   trigger,
                                     const std::vector<std::string>& found) {
  cJSON* message = newMessage("bluetooth");
  cJSON_AddStringToObject(message, "reason",
                          found.empty() ? "not_found" : "found");
  cJSON_AddStringToObject(message, "detail", triggerName(trigger));
  cJSON* refs = cJSON_AddArrayToObject(message, "bt_found");
  for (const std::string& ref : found) {
    cJSON_AddItemToArray(refs, cJSON_CreateString(ref.c_str()));
  }
  // Only a clock we trust gets to stamp the message - see StatusPublisher.
  int64_t epoch = 0;
  if (clock_.isTrusted() && clock_.nowUtc(epoch)) {
    cJSON_AddStringToObject(message, "time_utc",
                            CivilTime::formatIso(epoch).c_str());
  }

  std::string envelope;
  if (!publisher_.sealBare(finish(message), envelope)) {
    ESP_LOGW(TAG, "search could not be sealed - not recorded");
    return;
  }
  log_.submit(envelope);
}

bool BluetoothReporter::publishPairing(const PairingReport& report) {
  cJSON* message = newMessage("bt_pairing");
  cJSON_AddStringToObject(message, "session", report.session.c_str());
  cJSON_AddStringToObject(message, "state", stateName(report.state));

  switch (report.state) {
    case PairingReport::State::Scanning:
      addCandidates(message, report.candidates);
      break;
    case PairingReport::State::Code: {
      char code[8];
      snprintf(code, sizeof(code), "%06u",
               static_cast<unsigned>(report.code % 1000000U));
      cJSON_AddStringToObject(message, "code", code);
      cJSON_AddStringToObject(message, "ref", report.ref.c_str());
      break;
    }
    case PairingReport::State::Paired:
      cJSON_AddStringToObject(message, "protection",
                              protectionName(report.protection));
      cJSON_AddStringToObject(message, "ref", report.ref.c_str());
      break;
    case PairingReport::State::Pairing:
      cJSON_AddStringToObject(message, "ref", report.ref.c_str());
      break;
    case PairingReport::State::Failed:
      cJSON_AddStringToObject(message, "reason", failureName(report.failure));
      break;
    case PairingReport::State::None:
      break;
  }
  return publisher_.sealAndPublish("pairing", finish(message));
}

bool BluetoothReporter::publishRemoved(const std::string& ref) {
  cJSON* message = newMessage("bt_removed");
  cJSON_AddStringToObject(message, "ref", ref.c_str());
  return publisher_.sealAndPublish("removal", finish(message));
}

cJSON* BluetoothReporter::newMessage(const char* type) const {
  // Out of memory, this is null; every cJSON call below accepts that, finish()
  // then returns an empty text and sealing refuses it.
  cJSON* message = cJSON_CreateObject();
  cJSON_AddStringToObject(message, "device", deviceId_);
  cJSON_AddStringToObject(message, "type", type);
  return message;
}

void BluetoothReporter::addCandidates(
    cJSON* message, const std::vector<PairingCandidate>& candidates) {
  cJSON* list = cJSON_AddArrayToObject(message, "candidates");
  for (const PairingCandidate& candidate : candidates) {
    cJSON* item = cJSON_CreateObject();
    cJSON_AddNumberToObject(item, "n", candidate.number);
    if (!candidate.name.empty()) {
      cJSON_AddStringToObject(item, "name", candidate.name.c_str());
    }
    cJSON_AddStringToObject(item, "kind", categoryName(candidate.category));
    if (candidate.rssi != 0) {
      cJSON_AddNumberToObject(item, "rssi", candidate.rssi);
    }
    cJSON_AddBoolToObject(item, "pairable", candidate.pairable);
    cJSON_AddItemToArray(list, item);
  }
}

std::string BluetoothReporter::finish(cJSON* message) {
  std::string json;
  char*       printed = cJSON_PrintUnformatted(message);
  if (printed != nullptr) {
    json.assign(printed);
    cJSON_free(printed);
  }
  cJSON_Delete(message);
  return json;
}

const char* BluetoothReporter::triggerName(SearchTrigger trigger) {
  return trigger == SearchTrigger::Accelerometer ? "accelerometer" : "interval";
}

const char* BluetoothReporter::stateName(PairingReport::State state) {
  switch (state) {
    case PairingReport::State::Scanning:
      return "scanning";
    case PairingReport::State::Pairing:
      return "pairing";
    case PairingReport::State::Code:
      return "code";
    case PairingReport::State::Paired:
      return "paired";
    case PairingReport::State::Failed:
    case PairingReport::State::None:  // never published
      return "failed";
  }
  return "failed";  // unreachable; keeps the compiler sure every path returns
}

const char* BluetoothReporter::protectionName(
    PairingReport::Protection protection) {
  switch (protection) {
    case PairingReport::Protection::Secure:
      return "secure";
    case PairingReport::Protection::Weak:
      return "weak";
    case PairingReport::Protection::Copyable:
      return "copyable";
  }
  return "copyable";  // unreachable
}

const char* BluetoothReporter::failureName(PairingReport::Failure failure) {
  switch (failure) {
    case PairingReport::Failure::Timeout:
      return "timeout";
    case PairingReport::Failure::Rejected:
      return "rejected";
    case PairingReport::Failure::NotSupported:
      return "not_supported";
    case PairingReport::Failure::Limit:
      return "limit";
    case PairingReport::Failure::Other:
      return "other";
  }
  return "other";  // unreachable
}

const char* BluetoothReporter::categoryName(DeviceCategory category) {
  switch (category) {
    case DeviceCategory::Phone:
      return "phone";
    case DeviceCategory::Watch:
      return "watch";
    case DeviceCategory::Audio:
      return "audio";
    case DeviceCategory::Tag:
      return "tag";
    case DeviceCategory::Computer:
      return "computer";
    case DeviceCategory::Other:
      return "other";
  }
  return "other";  // unreachable
}

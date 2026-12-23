#include "bluetooth/BondVault.h"

#include <cstdint>
#include <cstdio>
#include <vector>

#include "esp_log.h"
#include "nvs.h"

static const char* TAG = "BondVault";

namespace {

// Where Bluedroid keeps its keys, as of ESP-IDF 5.3: CONFIG_FILE_PATH in
// btc_config.c and CONFIG_KEY in osi/config.c. The blobs are numbered from 0, each
// at most 1.5 kB, and the last one is the first shorter than that.
constexpr char kLiveNamespace[]  = "bt_config.conf";
constexpr char kVaultNamespace[] = "bt_vault";
constexpr char kKeyFormat[]      = "bt_cfg_key%d";

// 15 devices need about 5 kB; this only bounds the loop.
constexpr int kMaxBlobs = 16;

using Blob = std::vector<uint8_t>;

Blob readBlob(nvs_handle_t handle, int index) {
  char key[NVS_KEY_NAME_MAX_SIZE];
  snprintf(key, sizeof(key), kKeyFormat, index);
  size_t size = 0;
  Blob   blob;
  if (nvs_get_blob(handle, key, nullptr, &size) == ESP_OK && size > 0) {
    blob.resize(size);
    if (nvs_get_blob(handle, key, blob.data(), &size) != ESP_OK) {
      blob.clear();
    }
  }
  return blob;
}

// Copy every blob that differs, and erase the ones only `to` has.
bool mirror(const char* from, const char* to) {
  nvs_handle_t source;
  nvs_handle_t target;
  esp_err_t    err = nvs_open(from, NVS_READONLY, &source);
  if (err == ESP_ERR_NVS_NOT_FOUND) {
    return true;  // nothing has ever been paired
  }
  if (err != ESP_OK) {
    ESP_LOGE(TAG, "cannot open %s: %s", from, esp_err_to_name(err));
    return false;
  }
  err = nvs_open(to, NVS_READWRITE, &target);
  if (err != ESP_OK) {
    ESP_LOGE(TAG, "cannot open %s: %s", to, esp_err_to_name(err));
    nvs_close(source);
    return false;
  }

  bool changed = false;
  for (int i = 0; i < kMaxBlobs && err == ESP_OK; ++i) {
    const Blob wanted = readBlob(source, i);
    if (wanted == readBlob(target, i)) {
      continue;
    }
    char key[NVS_KEY_NAME_MAX_SIZE];
    snprintf(key, sizeof(key), kKeyFormat, i);
    err     = wanted.empty() ? nvs_erase_key(target, key)
                             : nvs_set_blob(target, key, wanted.data(),
                                            wanted.size());
    changed = true;
  }
  if (err == ESP_OK && changed) {
    err = nvs_commit(target);
  }
  nvs_close(source);
  nvs_close(target);

  if (err != ESP_OK) {
    ESP_LOGE(TAG, "copying the pairing keys failed: %s", esp_err_to_name(err));
    return false;
  }
  return true;
}

bool erase(const char* name) {
  nvs_handle_t handle;
  esp_err_t    err = nvs_open(name, NVS_READWRITE, &handle);
  if (err == ESP_OK) {
    err = nvs_erase_all(handle);
    if (err == ESP_OK) {
      err = nvs_commit(handle);
    }
    nvs_close(handle);
  }
  if (err != ESP_OK) {
    ESP_LOGE(TAG, "erasing %s failed: %s", name, esp_err_to_name(err));
  }
  return err == ESP_OK;
}

}  // namespace

bool BondVault::save() { return mirror(kLiveNamespace, kVaultNamespace); }

bool BondVault::restore() { return mirror(kVaultNamespace, kLiveNamespace); }

bool BondVault::wipe() {
  // Both, even when the first fails: every key erased is one less to steal.
  const bool vault = erase(kVaultNamespace);
  const bool live  = erase(kLiveNamespace);
  return vault && live;
}

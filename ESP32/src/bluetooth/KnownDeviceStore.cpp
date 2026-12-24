#include "bluetooth/KnownDeviceStore.h"

#include <algorithm>
#include <type_traits>

#include "esp_log.h"
#include "nvs.h"
#include "nvs_flash.h"

static const char* TAG = "KnownDevices";

namespace {

constexpr char kNamespace[]  = "bt_known";
constexpr char kDevicesKey[] = "devices";
constexpr char kCleanupKey[] = "cleanup";

// The list is stored as raw structs, so the blob's length doubles as the layout
// check: a size that is no multiple of the struct comes from another version.
static_assert(std::is_trivially_copyable<KnownDevice>::value,
              "KnownDevice is written to flash byte for byte");

}  // namespace

KnownDeviceStore::KnownDeviceStore() : cleanupPending_(false) {}

bool KnownDeviceStore::begin() {
  // Idempotent: WifiManager normally got here first, and it is also the one that
  // erases an unusable partition.
  esp_err_t err = nvs_flash_init();
  if (err != ESP_OK) {
    ESP_LOGE(TAG, "NVS unavailable: %s", esp_err_to_name(err));
    return false;
  }

  nvs_handle_t handle;
  err = nvs_open(kNamespace, NVS_READONLY, &handle);
  if (err == ESP_ERR_NVS_NOT_FOUND) {
    return true;  // nothing was ever stored
  }
  if (err != ESP_OK) {
    ESP_LOGE(TAG, "cannot open the list: %s", esp_err_to_name(err));
    return false;
  }

  size_t size = 0;
  if (nvs_get_blob(handle, kDevicesKey, nullptr, &size) == ESP_OK && size > 0) {
    if (size % sizeof(KnownDevice) != 0 ||
        size / sizeof(KnownDevice) > kMaxDevices) {
      ESP_LOGE(TAG, "the stored list has an unknown layout - ignored");
    } else {
      devices_.resize(size / sizeof(KnownDevice));
      if (nvs_get_blob(handle, kDevicesKey, devices_.data(), &size) != ESP_OK) {
        devices_.clear();
      }
    }
  }

  uint8_t cleanup = 0;
  nvs_get_u8(handle, kCleanupKey, &cleanup);
  cleanupPending_ = cleanup != 0;
  nvs_close(handle);

  for (KnownDevice& device : devices_) {
    device.ref[KnownDevice::kRefSize - 1] = '\0';  // never trust flash blindly
  }
  return true;
}

bool KnownDeviceStore::add(const KnownDevice& device) {
  const std::string ref = device.reference();
  const bool taken = std::any_of(
      devices_.begin(), devices_.end(),
      [&ref](const KnownDevice& known) { return known.reference() == ref; });
  if (full() || taken) {
    return false;
  }

  std::vector<KnownDevice> updated = devices_;
  updated.push_back(device);
  if (!save(updated, cleanupPending_)) {
    return false;
  }
  devices_ = std::move(updated);
  return true;
}

bool KnownDeviceStore::remove(const std::string& ref) {
  std::vector<KnownDevice> updated = devices_;
  updated.erase(std::remove_if(updated.begin(), updated.end(),
                               [&ref](const KnownDevice& known) {
                                 return known.reference() == ref;
                               }),
                updated.end());
  if (updated.size() == devices_.size() || !save(updated, true)) {
    return false;
  }
  devices_        = std::move(updated);
  cleanupPending_ = true;
  return true;
}

void KnownDeviceStore::cleanupDone() {
  if (save(devices_, false)) {
    cleanupPending_ = false;
  }
}

bool KnownDeviceStore::save(const std::vector<KnownDevice>& devices,
                            bool cleanupPending) {
  nvs_handle_t handle;
  esp_err_t    err = nvs_open(kNamespace, NVS_READWRITE, &handle);
  if (err == ESP_OK) {
    if (devices.empty()) {
      err = nvs_erase_key(handle, kDevicesKey);
      if (err == ESP_ERR_NVS_NOT_FOUND) {
        err = ESP_OK;
      }
    } else {
      err = nvs_set_blob(handle, kDevicesKey, devices.data(),
                         devices.size() * sizeof(KnownDevice));
    }
    if (err == ESP_OK) {
      err = nvs_set_u8(handle, kCleanupKey, cleanupPending ? 1 : 0);
    }
    if (err == ESP_OK) {
      err = nvs_commit(handle);
    }
    nvs_close(handle);
  }
  if (err != ESP_OK) {
    ESP_LOGE(TAG, "cannot store the list: %s", esp_err_to_name(err));
    return false;
  }
  return true;
}

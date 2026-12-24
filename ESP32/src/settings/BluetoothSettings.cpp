#include "settings/BluetoothSettings.h"

#include <algorithm>

#include "config/Config.h"

BluetoothSettings::BluetoothSettings()
    : enabled_(config::kDefaultBluetoothSearchEnabled),
      intervalSeconds_(config::kDefaultBluetoothIntervalSeconds),
      searchSeconds_(config::kDefaultBluetoothSearchSeconds) {}

void BluetoothSettings::clampToLimits() {
  intervalSeconds_ =
      std::min(std::max(intervalSeconds_, config::kMinBluetoothIntervalSeconds),
               config::kMaxBluetoothIntervalSeconds);
  searchSeconds_ =
      std::min(std::max(searchSeconds_, config::kMinBluetoothSearchSeconds),
               config::kMaxBluetoothSearchSeconds);
}

bool BluetoothSettings::operator==(const BluetoothSettings& other) const {
  return enabled_ == other.enabled_ &&
         intervalSeconds_ == other.intervalSeconds_ &&
         searchSeconds_ == other.searchSeconds_;
}

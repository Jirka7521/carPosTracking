#pragma once

// =============================================================================
//  SearchTrigger.h  -  Why a search for known devices was started.
// -----------------------------------------------------------------------------
//  Goes into the event history as the search's `detail`. The words must match the
//  API's DeviceEventClassifier; BluetoothReporter writes them.
// =============================================================================

#include <cstdint>

enum class SearchTrigger : uint8_t {
  Accelerometer,  // the car has just been touched or started
  Interval,       // the car is moving and the search interval has passed
};

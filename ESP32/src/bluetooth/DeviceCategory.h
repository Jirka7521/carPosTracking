#pragma once

// =============================================================================
//  DeviceCategory.h  -  What kind of thing a nearby Bluetooth device says it is.
// -----------------------------------------------------------------------------
//  Only a hint for the person choosing from the list, taken from what the device
//  broadcasts about itself. The wire words must match the API's
//  BluetoothCategoryNames; BluetoothReporter writes them.
// =============================================================================

#include <cstdint>

enum class DeviceCategory : uint8_t {
  Other,
  Phone,
  Watch,
  Audio,
  Tag,
  Computer,
};

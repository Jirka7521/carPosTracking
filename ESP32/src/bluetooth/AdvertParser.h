#pragma once

// =============================================================================
//  AdvertParser  -  What a nearby device says about itself.
// -----------------------------------------------------------------------------
//  Responsibility (single!): read the name and the kind of device out of the data
//  it broadcasts. BLE advertising data and Classic's extended inquiry response use
//  the same length-type-value layout, so one parser serves both.
//
//  Everything here comes from strangers' radios: lengths are checked against the
//  buffer, and a name is reduced to valid UTF-8, because one bad byte would make
//  the API reject the whole message it travels in.
//
//  Stateless, and free of ESP-IDF, so it can be run on a PC.
// =============================================================================

#include <cstddef>
#include <cstdint>

#include "bluetooth/BluetoothEvent.h"
#include "bluetooth/DeviceCategory.h"

class AdvertParser {
 public:
  // Fill in the name, category and isTag of `event` from `data`. Fields that are
  // not present keep what `event` already has.
  static void parse(const uint8_t* data, std::size_t length,
                    BluetoothEvent& event);

  // The kind of device a Classic "class of device" number stands for.
  static DeviceCategory fromClassOfDevice(uint32_t classOfDevice);

  // Copy a name of `length` bytes into `event`: cut at a whole character, invalid
  // UTF-8 replaced by '?'.
  static void copyName(const uint8_t* name, std::size_t length,
                       BluetoothEvent& event);

 private:
  static DeviceCategory fromAppearance(uint16_t appearance);
};

#pragma once

// =============================================================================
//  BluetoothAddress  -  Six bytes that name a Bluetooth radio.
// -----------------------------------------------------------------------------
//  A dependency-free value type, most significant byte first (the order Bluedroid
//  uses). It exists because a bare uint8_t[6] cannot be copied, compared or
//  returned. Never logged: an address identifies somebody's phone.
// =============================================================================

#include <cstdint>
#include <cstring>

struct BluetoothAddress {
  static constexpr std::size_t kSize = 6;

  uint8_t bytes[kSize] = {};

  static BluetoothAddress from(const uint8_t* raw) {
    BluetoothAddress address;
    memcpy(address.bytes, raw, kSize);
    return address;
  }

  bool operator==(const BluetoothAddress& other) const {
    return memcmp(bytes, other.bytes, kSize) == 0;
  }
  bool operator!=(const BluetoothAddress& other) const {
    return !(*this == other);
  }
};

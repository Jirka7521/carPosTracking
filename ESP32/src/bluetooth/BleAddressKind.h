#pragma once

// =============================================================================
//  BleAddressKind  -  How long a BLE address stays the same.
// -----------------------------------------------------------------------------
//  A BLE device picks what kind of address it broadcasts, and that decides whether
//  it can be recognised at all:
//
//      Fixed         public or static: always the same, so it can be recognised -
//                    and copied
//      Resolvable    changes every few minutes, but a device that has paired with it
//                    can compute that it is the same one
//      Anonymous     changes and cannot be recognised by anybody
// =============================================================================

#include <cstdint>

#include "bluetooth/BluetoothAddress.h"

enum class BleAddressKind : uint8_t { Fixed, Resolvable, Anonymous };

// `addressType` is Bluedroid's esp_ble_addr_type_t: 0 public, 1 random, 2 and 3 the
// identity addresses of a device that has already been resolved. The kind of a
// random address is in its two most significant bits (Core spec, Vol 6 B 1.3.2).
inline BleAddressKind bleAddressKind(const BluetoothAddress& address,
                                     uint8_t                 addressType) {
  if (addressType != 1) {
    return BleAddressKind::Fixed;
  }
  switch (address.bytes[0] >> 6) {
    case 0x3:
      return BleAddressKind::Fixed;
    case 0x1:
      return BleAddressKind::Resolvable;
    default:
      return BleAddressKind::Anonymous;
  }
}

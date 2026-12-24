#pragma once

// =============================================================================
//  KnownDevice  -  One Bluetooth device this tracker recognises.
// -----------------------------------------------------------------------------
//  A plain value, stored byte for byte in flash by KnownDeviceStore. It holds what
//  is needed to FIND the device; the key that proves it is really the one lives in
//  Bluedroid's own store (see BondVault). The dashboard's name for it is not here:
//  the device only ever speaks about it by `ref`, the random id both sides share.
//
//  How it is recognised:
//
//      Classic     paged by address; counts only once the link is encrypted with
//                  the stored key - an address alone is easy to copy
//      BleBonded   seen advertising, then connected to and encrypted, same rule
//      BleAddress  seen advertising from its fixed address. No key exists, so
//                  anybody could copy it; the owner has been told and accepted that
// =============================================================================

#include <cstdint>
#include <string>

#include "bluetooth/BluetoothAddress.h"

struct KnownDevice {
  // A GUID in its 36-character text form, plus the terminator.
  static constexpr std::size_t kRefSize = 37;

  enum class Method : uint8_t {
    Classic    = 1,
    BleBonded  = 2,
    BleAddress = 3,
  };

  char             ref[kRefSize] = {};
  Method           method        = Method::Classic;
  BluetoothAddress address;

  std::string reference() const { return std::string(ref); }
};

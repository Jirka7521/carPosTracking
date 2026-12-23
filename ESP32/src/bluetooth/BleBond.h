#pragma once

// =============================================================================
//  BleBond  -  The stored pairing of one BLE device, as far as a search needs it.
// -----------------------------------------------------------------------------
//  A plain value filled in by BluetoothStack. `resolves()` answers the question a
//  phone's ever-changing address raises: is this advertiser the device we paired
//  with? The answer is a first filter only - a recorded address resolves too - so
//  the search still connects and encrypts before it believes it.
// =============================================================================

#include <cstdint>

#include "bluetooth/BluetoothAddress.h"

struct BleBond {
  static constexpr std::size_t kKeySize = 16;

  BluetoothAddress address;          // what Bluedroid files the pairing under
  BluetoothAddress identity;         // the fixed address behind the changing ones
  bool             hasIdentity = false;
  bool             hasLinkKey  = false;
  uint8_t          identityKey[kKeySize] = {};  // the IRK, least significant first
  uint8_t          linkKey[kKeySize]     = {};  // the LTK

  // Whether the advertiser at `seen` claims to be this device: by either stored
  // address, or because its private address was made with this identity key.
  bool resolves(const BluetoothAddress& seen) const;
};

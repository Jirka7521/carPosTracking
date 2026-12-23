#pragma once

// =============================================================================
//  PairingCandidate  -  One device a pairing scan has found.
// -----------------------------------------------------------------------------
//  A plain value. `number` is how the dashboard names it when the person picks it;
//  the address never leaves this tracker.
// =============================================================================

#include <cstdint>
#include <string>

#include "bluetooth/BluetoothAddress.h"
#include "bluetooth/BluetoothTransport.h"
#include "bluetooth/DeviceCategory.h"

struct PairingCandidate {
  int                number = 0;
  std::string        name;  // empty when it broadcasts none
  DeviceCategory     category    = DeviceCategory::Other;
  int                rssi        = 0;  // 0 = unknown
  // False for a device that can only be recognised by its fixed address.
  bool               pairable    = true;
  BluetoothTransport transport   = BluetoothTransport::Classic;
  BluetoothAddress   address;
  uint8_t            addressType = 0;
};

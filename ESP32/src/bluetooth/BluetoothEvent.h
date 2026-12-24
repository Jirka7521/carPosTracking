#pragma once

// =============================================================================
//  BluetoothEvent  -  One thing a radio job has to react to.
// -----------------------------------------------------------------------------
//  Bluedroid reports through callbacks on its own task; the main task has things to
//  say too ("pair number 2", "the codes match", "stop"). Both become one of these
//  in one queue, so a search or a pairing is plain sequential code that waits for
//  the next event - with no locks and no callback that must not block.
//
//  Copied by value through a FreeRTOS queue, hence plain old data throughout.
// =============================================================================

#include <cstdint>

#include "bluetooth/BluetoothAddress.h"
#include "bluetooth/BluetoothTransport.h"
#include "bluetooth/DeviceCategory.h"
#include "bluetooth/KnownDevice.h"

struct BluetoothEvent {
  // Longest device name carried, in bytes of UTF-8. The API keeps no more.
  static constexpr std::size_t kNameSize = 41;

  enum class Type : uint8_t {
    // --- from the radio ---
    Seen,           // a device is nearby: rssi, name, category, addressType, isTag
    InquiryEnded,   // the Classic discovery is over
    Connected,      // a BLE link is up
    Encrypted,      // the link now uses a key - the proof of identity
    NewKey,         // a NEW key was agreed: right when pairing, a forgery otherwise
    CodeShown,      // compare `code` with the other screen; `secure` once accepted
    CodeNotPossible,// the device wants a PIN or a typed passkey
    LinkFailed,     // could not connect, authenticate or encrypt; or the link closed

    // --- from the main task ---
    Select,         // pair candidate `number` and store it as `ref`
    Confirm,        // the codes match (`accepted`), or do not
    Cancel,         // stop whatever is running
  };

  Type               type        = Type::Cancel;
  BluetoothTransport transport   = BluetoothTransport::Classic;
  BluetoothAddress   address;
  uint8_t            addressType = 0;  // esp_ble_addr_type_t, BLE only
  DeviceCategory     category    = DeviceCategory::Other;
  int8_t             rssi        = 0;  // 0 = unknown
  bool               isTag       = false;
  bool               secure      = false;  // NewKey: agreed with a compared code
  bool               accepted    = false;
  int32_t            number      = -1;
  uint32_t           code        = 0;
  char               name[kNameSize]               = {};
  char               ref[KnownDevice::kRefSize]    = {};
};

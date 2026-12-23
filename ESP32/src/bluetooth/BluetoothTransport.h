#pragma once

// =============================================================================
//  BluetoothTransport.h  -  Which of the two Bluetooth protocols is meant.
// -----------------------------------------------------------------------------
//  Classic is what phones, watches and headphones pair with; Ble is what tags and
//  bands use. They share an antenna and little else - address space, pairing and
//  connection set-up all differ, so nearly every radio call needs to know.
// =============================================================================

#include <cstdint>

enum class BluetoothTransport : uint8_t {
  Classic,
  Ble,
};

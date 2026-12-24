#pragma once

// =============================================================================
//  BluetoothCommand  -  One verified instruction from the server.
// -----------------------------------------------------------------------------
//  A plain value. Only CommandVerifier makes one, so holding a BluetoothCommand
//  means the signature, the addressee and the freshness have been checked.
// =============================================================================

#include <cstdint>
#include <string>

struct BluetoothCommand {
  enum class Type : uint8_t {
    Scan,     // start pairing session `session` - or repeat where it stands
    Pair,     // pair number `candidate` and store it as `ref`
    Confirm,  // the codes match (`accept`), or do not
    Cancel,   // end the session
    Remove,   // forget the known device `ref`
  };

  Type        type = Type::Cancel;
  std::string session;
  std::string ref;
  int         candidate = -1;
  bool        accept    = false;
};

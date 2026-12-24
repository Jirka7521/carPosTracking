#pragma once

// =============================================================================
//  PairingReport  -  Where a pairing session stands right now.
// -----------------------------------------------------------------------------
//  A plain value the worker task updates and the main task sends to the dashboard.
//  Always the complete state, never a change to it: a report that gets lost costs
//  nothing, the next one says everything again.
// =============================================================================

#include <cstdint>
#include <string>
#include <vector>

#include "bluetooth/KnownDevice.h"
#include "bluetooth/PairingCandidate.h"

struct PairingReport {
  // None: nothing to tell - no session yet, or it was called off.
  enum class State : uint8_t { None, Scanning, Pairing, Code, Paired, Failed };

  // How hard the finished pairing is to imitate - see KnownDevice.
  enum class Protection : uint8_t {
    Secure,    // a code was compared on both screens
    Weak,      // a key, but agreed without anybody checking who with
    Copyable,  // no key, only an address
  };

  enum class Failure : uint8_t {
    Timeout,       // nobody took the next step, or the device stopped answering
    Rejected,      // refused on the device, or the codes did not match
    NotSupported,  // the device cannot be recognised later
    Limit,         // the list is full
    Other,
  };

  uint32_t    revision = 0;  // rises with every change
  std::string session;
  State       state = State::None;

  std::vector<PairingCandidate> candidates;               // Scanning
  std::string                   ref;                      // Pairing onwards
  uint32_t                      code = 0;                 // Code
  Protection                    protection = Protection::Copyable;  // Paired
  KnownDevice                   device;                   // Paired
  Failure                       failure = Failure::Other; // Failed
};

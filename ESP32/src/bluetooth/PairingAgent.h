#pragma once

// =============================================================================
//  PairingAgent  -  One pairing session, from scan to stored key.
// -----------------------------------------------------------------------------
//  Responsibility (single!): show what is nearby, pair the one device somebody
//  picks on the dashboard, and say how it went:
//
//      Scanning --Select--> Pairing --(code)--> Code --Confirm--> Pairing --> Paired
//          \___________________\__________________\___________________\---> Failed
//
//  The dashboard acts as this tracker's screen and buttons: the six-digit code the
//  phone shows is compared there. That comparison is what keeps somebody in the next
//  car from slipping in between, so a pairing made with it is "secure"; a device
//  without a screen gets the same key, but only "weak" protection.
//
//  run() blocks the BluetoothWorker task; the person's choices reach it as events in
//  BluetoothStack's queue. report() may be called from any task at any time. Adding
//  the new device to KnownDeviceStore is left to the main task, which owns it.
// =============================================================================

#include <cstdint>
#include <string>
#include <vector>

#include "bluetooth/BleBond.h"
#include "bluetooth/BluetoothStack.h"
#include "bluetooth/BondVault.h"
#include "bluetooth/CandidateList.h"
#include "bluetooth/KnownDevice.h"
#include "bluetooth/PairingReport.h"
#include "freertos/FreeRTOS.h"
#include "freertos/semphr.h"

class PairingAgent {
 public:
  // `stepTimeoutMs` bounds each step that waits for a person.
  PairingAgent(BluetoothStack& stack, BondVault& vault, uint32_t stepTimeoutMs);

  // Run the session. `known` devices are left out of the list.
  void run(const std::string& session, const std::vector<KnownDevice>& known);

  PairingReport report() const;

 private:
  using Failure    = PairingReport::Failure;
  using Protection = PairingReport::Protection;

  // How one step ended.
  enum class Step : uint8_t { Done, Failed, Cancelled };

  Step scan(PairingCandidate& chosen, std::string& ref);
  Step pair(const PairingCandidate& chosen, const std::string& ref,
            KnownDevice& device, Protection& protection);
  Step pairClassic(const PairingCandidate& chosen, bool& codeCompared);
  Step pairBle(const PairingCandidate& chosen, bool& codeCompared,
               BluetoothAddress& storedAs);

  // Show the code and wait for the verdict from the dashboard.
  Step compareCode(const BluetoothEvent& shown);

  // Shared by both protocols: follow the exchange until `wanted` arrives.
  Step follow(BluetoothTransport transport, BluetoothEvent::Type wanted,
              bool& codeCompared, BluetoothEvent& last);

  bool isKnown(const BluetoothEvent& seen) const;

  // The next event; Cancel is remembered in cancelled_. False when time is up.
  bool next(BluetoothEvent& event, int64_t deadlineUs);

  Step fail(Failure failure);

  // Change the report under the lock and count it as a new revision.
  template <typename Change>
  void update(Change change);

  BluetoothStack&          stack_;
  BondVault&               vault_;
  const uint32_t           stepTimeoutMs_;
  SemaphoreHandle_t        mutex_;
  PairingReport            report_;
  std::vector<KnownDevice> known_;
  std::vector<BleBond>     bonds_;
  Failure                  failure_;
  bool                     cancelled_;
};

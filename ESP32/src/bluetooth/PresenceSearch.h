#pragma once

// =============================================================================
//  PresenceSearch  -  One look around: which known devices are here?
// -----------------------------------------------------------------------------
//  Responsibility (single!): run one search from radio up to radio down and say who
//  was found. When to search and what it means is somebody else's business.
//
//  An address proves nothing - copying one takes minutes. So wherever a key exists,
//  a device counts as present only after the link has been encrypted with it:
//
//      Classic     call the device by its address, encrypt
//      BLE bonded  wait for an advert that claims to be it, connect, encrypt
//      BLE fixed   an advert from its address is all there is (see KnownDevice)
//
//  A device that answers under a known address but wants to agree on a NEW key is an
//  impostor or a phone that has deleted the pairing. Either way it is not counted,
//  and it is left alone for the rest of the search.
//
//  The search ends when everybody has been found or the time is up - but never
//  before each device has been tried once, so fifteen phones and a ten-second
//  search cannot make the last ones look absent.
//
//  Runs on the BluetoothWorker task and blocks it. A Cancel event ends it early.
// =============================================================================

#include <cstdint>
#include <string>
#include <vector>

#include "bluetooth/BleBond.h"
#include "bluetooth/BluetoothStack.h"
#include "bluetooth/BondVault.h"
#include "bluetooth/KnownDevice.h"

class PresenceSearch {
 public:
  enum class Outcome : uint8_t {
    Completed,  // the answer is in `found`, also when it is empty
    Cancelled,  // something more urgent came up
    Failed,     // the radio did not start - this says nothing about who is here
  };

  PresenceSearch(BluetoothStack& stack, BondVault& vault);

  Outcome run(const std::vector<KnownDevice>& devices, uint32_t seconds,
              std::vector<std::string>& found);

 private:
  enum class Status : uint8_t { Missing, Present, Impostor };

  struct Target {
    KnownDevice device;
    Status      status = Status::Missing;
  };

  // What ended a wait for one device.
  enum class Answer : uint8_t { Proven, Impostor, Nothing };

  void searchRounds(uint32_t seconds);

  // Listen for adverts, then prove the bonded devices heard.
  void listen();
  void prove(Target& target, const BluetoothAddress& address,
             uint8_t addressType);

  // Call one Classic device.
  void call(Target& target, uint32_t pageTimeoutMs);

  // Wait until the device proves itself, fails or `timeoutMs` passes. A null
  // address accepts events about any device of that protocol.
  Answer awaitProof(BluetoothTransport transport, const BluetoothAddress* address,
                    uint32_t timeoutMs);

  // The next event, with Cancel already dealt with. False when time is up or the
  // search has been cancelled.
  bool next(BluetoothEvent& event, int64_t deadlineUs);

  std::size_t missing(BluetoothTransport transport) const;
  const BleBond* bondOf(const KnownDevice& device) const;

  BluetoothStack&      stack_;
  BondVault&           vault_;
  std::vector<Target>  targets_;
  std::vector<BleBond> bonds_;
  bool                 cancelled_;
};

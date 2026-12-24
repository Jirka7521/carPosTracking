#pragma once

// =============================================================================
//  CandidateList  -  What the person can choose from while pairing.
// -----------------------------------------------------------------------------
//  Responsibility (single!): turn the stream of sightings into a short, stable
//  list. Numbers and order never change once given out - a list that reshuffles
//  under the pointer gets the wrong device paired.
//
//  Not everything nearby is worth offering:
//
//      Classic  always: only a device that has been made discoverable answers
//      BLE      only with a name, a known kind or as a tag; the rest are anonymous
//               and nobody could tell which one is theirs. One with a fixed address
//               is offered as "not pairable" - see KnownDevice::Method::BleAddress
//
//  A device that speaks both protocols appears once, as Classic, which is the one
//  phones and watches pair over.
// =============================================================================

#include <cstddef>
#include <vector>

#include "bluetooth/BluetoothEvent.h"
#include "bluetooth/PairingCandidate.h"

class CandidateList {
 public:
  // The most entries one report carries; the API reads no more.
  static constexpr std::size_t kMaxCandidates = 20;

  // BLE entries stop here, so that a street full of beacons cannot crowd out the
  // phone that is found a few seconds later.
  static constexpr std::size_t kMaxBleCandidates = 14;

  // Take in one sighting. True when the list looks different afterwards - a new
  // entry or a name learnt late. A changed signal alone does not count.
  bool note(const BluetoothEvent& seen);

  // The candidate with this number, or nullptr.
  const PairingCandidate* find(int number) const;

  const std::vector<PairingCandidate>& all() const { return candidates_; }

 private:
  static bool isWorthOffering(const BluetoothEvent& seen);

  std::vector<PairingCandidate> candidates_;
};

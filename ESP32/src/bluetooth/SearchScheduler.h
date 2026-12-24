#pragma once

// =============================================================================
//  SearchScheduler  -  When is it time to look for known devices?
// -----------------------------------------------------------------------------
//  Responsibility (single!): decide when a search is due. It starts none itself.
//
//      something moved the car  ->  at once
//      still checking / moving  ->  every interval_s, from start to start, whether
//                                   or not the last search found anybody
//      parked                   ->  never
//
//  "Something moved the car" is a check started by the accelerometer. A check that
//  begins with a power-on says nothing about the car, so there the search waits for
//  the first fast fix.
//
//  A tracker that sleeps between moving reports reboots every time, so the time
//  since the last search survives in RTC memory - as an elapsed time with the sleep
//  already added, for the reason given in MotionTracker.
//
//  Runs on the MAIN task only.
// =============================================================================

#include <cstdint>

#include "bluetooth/SearchTrigger.h"
#include "motion/MotionTracker.h"
#include "settings/BluetoothSettings.h"

class SearchScheduler {
 public:
  SearchScheduler();

  // Take over what the last sleep left behind. Once, early.
  void begin();

  // Whether a search should start now, and why.
  bool isDue(const BluetoothSettings& settings, const MotionTracker& motion,
             SearchTrigger& trigger);

  // A search has started: the interval runs from here.
  void noteStarted();

  // The search was called off before it could answer; it is due again.
  void noteCancelled(SearchTrigger trigger);

  // Milliseconds until the next search, or -1 when none is planned.
  int64_t msUntilNext(const BluetoothSettings& settings) const;

  // Call right before a deep sleep of `sleepMs`.
  void prepareForSleep(uint32_t sleepMs);

 private:
  bool          active_;       // the car is being checked or moving
  bool          resumed_;      // lastStartUs_ comes from before a deep sleep
  bool          dueNow_;
  SearchTrigger dueTrigger_;   // meaningful while dueNow_
  bool          everStarted_;  // whether lastStartUs_ means anything
  int64_t       lastStartUs_;  // esp_timer clock; negative after a sleep
};

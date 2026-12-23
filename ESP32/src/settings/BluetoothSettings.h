#pragma once

// =============================================================================
//  BluetoothSettings  -  The knobs of the search for known Bluetooth devices.
// -----------------------------------------------------------------------------
//  Responsibility (single!): hold one *valid* "motion.bluetooth" block of the
//  runtime settings - a small value object, copyable and comparable:
//
//      enabled()          look for known devices at all
//      intervalSeconds()  time from the start of one search to the next, whether
//                         or not the last one found anybody
//      searchSeconds()    how long one search looks before it reports "nobody"
//
//  WHEN a search is due lives in SearchScheduler, HOW it is done in
//  PresenceSearch; this class only keeps the numbers valid.
// =============================================================================

#include <cstdint>

class BluetoothSettings {
 public:
  // The Config.h defaults.
  BluetoothSettings();

  bool     enabled() const { return enabled_; }
  uint32_t intervalSeconds() const { return intervalSeconds_; }
  uint32_t searchSeconds() const { return searchSeconds_; }

  void setEnabled(bool enabled) { enabled_ = enabled; }
  void setIntervalSeconds(uint32_t seconds) { intervalSeconds_ = seconds; }
  void setSearchSeconds(uint32_t seconds) { searchSeconds_ = seconds; }

  // Pin both durations into the ranges from Config.h.
  void clampToLimits();

  bool operator==(const BluetoothSettings& other) const;
  bool operator!=(const BluetoothSettings& other) const {
    return !(*this == other);
  }

 private:
  bool     enabled_;
  uint32_t intervalSeconds_;
  uint32_t searchSeconds_;
};

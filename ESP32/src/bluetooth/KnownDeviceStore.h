#pragma once

// =============================================================================
//  KnownDeviceStore  -  The list of known Bluetooth devices, kept in flash.
// -----------------------------------------------------------------------------
//  Responsibility (single!): remember which devices this tracker recognises, across
//  deep sleep, power loss and re-flashing. One NVS blob in a namespace of its own;
//  it is rewritten only when a device is added or removed, so wear is no concern.
//
//  In NVS and not on the SD card on purpose: the card can be taken out and read,
//  and this list - with Bluedroid's keys beside it - is what makes a phone
//  recognised.
//
//  Runs on the MAIN task only. The search gets a copy of the list.
// =============================================================================

#include <cstddef>
#include <string>
#include <vector>

#include "bluetooth/KnownDevice.h"

class KnownDeviceStore {
 public:
  // The most devices one tracker keeps. Must match the API's
  // BluetoothRules.MaxDevices, and Bluedroid's CONFIG_BT_SMP_MAX_BONDS must not be
  // smaller (sdkconfig.defaults).
  static constexpr std::size_t kMaxDevices = 15;

  KnownDeviceStore();

  // Bring up NVS if nobody has yet, and read the list. False when flash cannot be
  // used - then nothing can be remembered and the feature stays off.
  bool begin();

  const std::vector<KnownDevice>& all() const { return devices_; }
  bool empty() const { return devices_.empty(); }
  bool full() const { return devices_.size() >= kMaxDevices; }

  // Add one device. False when the list is full, the reference is taken or flash
  // refuses - in every case the stored list is unchanged.
  bool add(const KnownDevice& device);

  // Forget the device with this reference. False when it is not in the list or
  // flash refuses.
  bool remove(const std::string& ref);

  // Whether Bluedroid may still hold a key of a device that is no longer listed.
  // Set by remove() and cleared once the keys have really been erased, in flash, so
  // that a reboot in between does not forget to finish the job.
  bool cleanupPending() const { return cleanupPending_; }
  void cleanupDone();

 private:
  bool save(const std::vector<KnownDevice>& devices, bool cleanupPending);

  std::vector<KnownDevice> devices_;
  bool                     cleanupPending_;
};

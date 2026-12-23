#pragma once

// =============================================================================
//  BluetoothReporter  -  Tell the server what the Bluetooth side has found out.
// -----------------------------------------------------------------------------
//  Responsibility (single!): word three status messages and hand them on.
//  StatusPublisher seals them like every other one, so names and codes stay hidden
//  from the broker.
//
//      search over      through EventLog: it HAPPENED, so out of range it waits on
//                       the SD card - every search ends up in the history
//      pairing state    live or not at all: a dialogue is only worth something while
//                       somebody is looking at it
//      device forgotten live; the server asks again at the next connection anyway
//
//      {"device":"GNSS01","type":"bluetooth","reason":"found",
//       "detail":"accelerometer","bt_found":["<ref>"],"time_utc":"..."}
//      {"device":"GNSS01","type":"bt_pairing","session":"<id>","state":"scanning",
//       "candidates":[{"n":1,"name":"Pixel","kind":"phone","rssi":-52,
//                      "pairable":true}]}
//      {"device":"GNSS01","type":"bt_removed","ref":"<ref>"}
//
//  The words must match BluetoothStatusParser, DeviceEventClassifier and
//  DeviceStatusPayloadDto in the API.
//
//  Runs on the MAIN task only, like everything that seals.
// =============================================================================

#include <string>
#include <vector>

#include "bluetooth/PairingReport.h"
#include "bluetooth/SearchTrigger.h"
#include "cJSON.h"
#include "events/EventLog.h"
#include "mqtt/StatusPublisher.h"
#include "util/DeviceClock.h"

class BluetoothReporter {
 public:
  // Borrows everything.
  BluetoothReporter(StatusPublisher& publisher, EventLog& log,
                    DeviceClock& clock, const char* deviceId);

  // Record one finished search. `found` holds the references of those present.
  void recordSearch(SearchTrigger trigger, const std::vector<std::string>& found);

  // Publish where the pairing stands. True only on confirmed delivery.
  bool publishPairing(const PairingReport& report);

  // Publish that a device has been forgotten. True only on confirmed delivery.
  bool publishRemoved(const std::string& ref);

 private:
  static const char* triggerName(SearchTrigger trigger);
  static const char* stateName(PairingReport::State state);
  static const char* protectionName(PairingReport::Protection protection);
  static const char* failureName(PairingReport::Failure failure);
  static const char* categoryName(DeviceCategory category);

  // A new message with the members every one of them starts with.
  cJSON* newMessage(const char* type) const;
  static void addCandidates(cJSON* message,
                            const std::vector<PairingCandidate>& candidates);

  // Print `message` and free it.
  static std::string finish(cJSON* message);

  StatusPublisher& publisher_;
  EventLog&        log_;
  DeviceClock&     clock_;
  const char*      deviceId_;
};

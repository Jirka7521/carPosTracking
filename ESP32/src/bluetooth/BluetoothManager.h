#pragma once

// =============================================================================
//  BluetoothManager  -  Everything Bluetooth, as the main loop sees it.
// -----------------------------------------------------------------------------
//  Responsibility (single!): decide what the one radio does next, and connect its
//  results to flash and to the server. The work itself is elsewhere:
//
//      commands   CommandInbox -> CommandVerifier     --+
//      timing     SearchScheduler                     --+--> here
//      work       PairingAgent, PresenceSearch, on the BluetoothWorker task
//      memory     KnownDeviceStore, BondVault
//      server     BluetoothReporter
//
//  One job at a time, in this order of importance:
//
//      pairing   somebody is standing there waiting; a running search is called off
//                and repeated afterwards
//      cleanup   erase the keys of a removed device
//      search    see SearchScheduler
//
//  The parts are members rather than borrowed collaborators: they serve nobody else,
//  and main() should not have to know there are ten of them.
//
//  It does nothing at all until begin() has succeeded - without a command key or
//  without flash the tracker simply runs as if there were no Bluetooth.
//
//  Everything runs on the MAIN task and returns quickly, apart from waiting for the
//  broker to confirm a message. Call service() wherever the loop passes through.
// =============================================================================

#include <cstdint>
#include <string>
#include <vector>

#include "bluetooth/BluetoothReporter.h"
#include "bluetooth/BluetoothStack.h"
#include "bluetooth/BluetoothWorker.h"
#include "bluetooth/BondVault.h"
#include "bluetooth/CommandInbox.h"
#include "bluetooth/CommandVerifier.h"
#include "bluetooth/KnownDeviceStore.h"
#include "bluetooth/PairingAgent.h"
#include "bluetooth/PresenceSearch.h"
#include "bluetooth/SearchScheduler.h"
#include "motion/MotionTracker.h"
#include "mqtt/CommandGreeting.h"
#include "mqtt/MqttClient.h"
#include "settings/BluetoothSettings.h"

class BluetoothManager {
 public:
  // Borrows everything. The values come from Config.h.
  BluetoothManager(MqttClient& mqtt, StatusPublisher& publisher, EventLog& log,
                   DeviceClock& clock, const char* deviceId,
                   const char* deviceName, const char* commandTopic,
                   const char* commandPublicKeyPem, uint32_t pairingTimeoutMs,
                   uint32_t pairingLingerMs);

  // Read the stored devices and subscribe to commands. After WiFi (which brings up
  // NVS) and before MqttClient::begin(). False - and off for this boot - when a
  // part it cannot do without is missing.
  bool begin();

  // What to add to the "online" message of connection number `connection`. Asked
  // again for the same connection it answers with the same nonce. False when off.
  bool greet(uint32_t connection, CommandGreeting& greeting);

  // Obey commands, collect results, start what is due.
  void service(const BluetoothSettings& settings, const MotionTracker& motion);

  // Whether the device has to stay awake for Bluetooth.
  bool busy() const;

  // Milliseconds until the next search, or -1 when none is planned.
  int64_t msUntilNextSearch(const BluetoothSettings& settings) const;

  // Call right before a deep sleep of `sleepMs`.
  void prepareForSleep(uint32_t sleepMs);

  // Call off whatever runs and wait for the radio to be down. Before the power goes.
  void stop();

 private:
  enum class Job : uint8_t { None, Search, Pairing, Cleanup };

  void obey(const BluetoothCommand& command);
  void requestPairing(const std::string& session);
  void forget(const std::string& ref);
  void postToPairing(const BluetoothCommand& command);
  void cancelJob();

  // Take in the result of a job that has ended.
  void collect();
  void collectSearch();
  void collectPairing();

  // Start the most important job there is.
  void startNext(const BluetoothSettings& settings, const MotionTracker& motion);
  void startPairing();
  void startCleanup();
  void startSearch(SearchTrigger trigger, uint32_t seconds);

  // Runs on the worker task.
  void cleanUp();

  // Send what the server has not confirmed yet.
  void publishPending();

  MqttClient&       mqtt_;
  const uint32_t    pairingLingerMs_;

  KnownDeviceStore  store_;
  BondVault         vault_;
  BluetoothStack    stack_;
  BluetoothWorker   worker_;
  PresenceSearch    search_;
  PairingAgent      pairing_;
  CommandInbox      inbox_;
  CommandVerifier   verifier_;
  SearchScheduler   scheduler_;
  BluetoothReporter reporter_;

  bool     enabled_;
  uint32_t greetedConnection_;  // the one the current nonce belongs to; 0 = none

  // --- The running job. The worker writes the results, the main task reads them
  //     once it has ended - see BluetoothWorker.
  Job                      job_;
  std::string              jobSession_;  // of the pairing running
  SearchTrigger            searchTrigger_;
  PresenceSearch::Outcome  searchOutcome_;
  std::vector<std::string> searchFound_;
  bool                     cleanupOk_;
  std::vector<KnownDevice> cleanupKeep_;

  // --- Waiting for their turn
  std::string requestedSession_;  // a pairing to start; empty = none
  bool        cleanupTried_;      // once per boot, or a bad flash keeps us awake

  // --- Waiting to be confirmed by the server
  PairingReport            outgoing_;
  bool                     outgoingUnsent_;
  std::vector<std::string> removedUnsent_;
  int64_t                  nextPublishUs_;
  int64_t                  awakeUntilUs_;
};

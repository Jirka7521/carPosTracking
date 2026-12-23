#include "bluetooth/BluetoothManager.h"

#include <algorithm>
#include <cstring>
#include <utility>

#include "esp_log.h"
#include "esp_timer.h"
#include "freertos/FreeRTOS.h"
#include "freertos/task.h"

static const char* TAG = "Bluetooth";

namespace {

constexpr int64_t kUsPerMs = 1000LL;

// A growing list of candidates goes out this often at most: each message blocks the
// main loop until the broker has it.
constexpr int64_t kScanReportPeriodUs = 2000LL * kUsPerMs;

// Pause after a message the broker did not confirm.
constexpr int64_t kPublishRetryUs = 5000LL * kUsPerMs;

// How long a shutdown waits for the radio. A job reacts to a cancellation at once
// but may be in the middle of starting or stopping the stack.
constexpr uint32_t kStopTimeoutMs  = 8000;
constexpr uint32_t kStopPollStepMs = 50;

}  // namespace

BluetoothManager::BluetoothManager(
    MqttClient& mqtt, StatusPublisher& publisher, EventLog& log,
    DeviceClock& clock, const char* deviceId, const char* deviceName,
    const char* commandTopic, const char* commandPublicKeyPem,
    uint32_t pairingTimeoutMs, uint32_t pairingLingerMs)
    : mqtt_(mqtt),
      pairingLingerMs_(pairingLingerMs),
      stack_(deviceName),
      search_(stack_, vault_),
      pairing_(stack_, vault_, pairingTimeoutMs),
      inbox_(mqtt, commandTopic),
      verifier_(commandPublicKeyPem, deviceId),
      reporter_(publisher, log, clock, deviceId),
      enabled_(false),
      greetedConnection_(0),
      job_(Job::None),
      searchTrigger_(SearchTrigger::Interval),
      searchOutcome_(PresenceSearch::Outcome::Failed),
      cleanupOk_(false),
      cleanupTried_(false),
      outgoingUnsent_(false),
      nextPublishUs_(0),
      awakeUntilUs_(0) {}

bool BluetoothManager::begin() {
  scheduler_.begin();
  enabled_ = verifier_.begin() && store_.begin() && stack_.begin() &&
             inbox_.begin();
  if (!enabled_) {
    ESP_LOGW(TAG, "off for this boot - everything else runs as usual.");
    return false;
  }
  ESP_LOGI(TAG, "ready; %u known device(s).", (unsigned)store_.all().size());
  return true;
}

bool BluetoothManager::greet(uint32_t connection, CommandGreeting& greeting) {
  if (!enabled_) {
    return false;
  }
  if (connection != greetedConnection_ || verifier_.nonce().empty()) {
    verifier_.newNonce();
    greetedConnection_ = connection;
  }
  greeting.nonce = verifier_.nonce();
  greeting.knownRefs.clear();
  for (const KnownDevice& device : store_.all()) {
    greeting.knownRefs.push_back(device.reference());
  }
  return true;
}

void BluetoothManager::service(const BluetoothSettings& settings,
                               const MotionTracker&     motion) {
  if (!enabled_) {
    return;
  }

  for (const std::string& message : inbox_.takeAll()) {
    BluetoothCommand command;
    if (verifier_.open(message, command)) {
      obey(command);
    }
  }
  collect();
  startNext(settings, motion);
  publishPending();
}

bool BluetoothManager::busy() const {
  return enabled_ &&
         (job_ != Job::None || !requestedSession_.empty() ||
          esp_timer_get_time() < awakeUntilUs_);
}

int64_t BluetoothManager::msUntilNextSearch(
    const BluetoothSettings& settings) const {
  return enabled_ && !store_.empty() ? scheduler_.msUntilNext(settings) : -1;
}

void BluetoothManager::prepareForSleep(uint32_t sleepMs) {
  scheduler_.prepareForSleep(sleepMs);
}

void BluetoothManager::stop() {
  if (!worker_.busy()) {
    return;
  }
  cancelJob();
  for (uint32_t waitedMs = 0; worker_.busy() && waitedMs < kStopTimeoutMs;
       waitedMs += kStopPollStepMs) {
    vTaskDelay(pdMS_TO_TICKS(kStopPollStepMs));
  }
  if (worker_.busy()) {
    ESP_LOGW(TAG, "radio still up after %ums - shutting down regardless.",
             (unsigned)kStopTimeoutMs);
  }
}

// ---- Commands ---------------------------------------------------------------

void BluetoothManager::obey(const BluetoothCommand& command) {
  switch (command.type) {
    case BluetoothCommand::Type::Scan:
      requestPairing(command.session);
      break;
    case BluetoothCommand::Type::Pair:
    case BluetoothCommand::Type::Confirm:
      postToPairing(command);
      break;
    case BluetoothCommand::Type::Cancel:
      if (command.session == requestedSession_) {
        requestedSession_.clear();
      }
      postToPairing(command);
      break;
    case BluetoothCommand::Type::Remove:
      forget(command.ref);
      break;
  }
}

void BluetoothManager::requestPairing(const std::string& session) {
  // The server repeats this after every reconnect, not knowing how far we are: say
  // it again instead of starting over.
  if (session == outgoing_.session &&
      outgoing_.state != PairingReport::State::None) {
    outgoingUnsent_ = true;
    nextPublishUs_  = 0;
    return;
  }
  if (session == requestedSession_ ||
      (job_ == Job::Pairing && session == jobSession_)) {
    return;
  }

  ESP_LOGI(TAG, "pairing requested from the dashboard.");
  requestedSession_ = session;
  if (job_ == Job::Search || job_ == Job::Pairing) {
    cancelJob();
  }
}

void BluetoothManager::postToPairing(const BluetoothCommand& command) {
  if (job_ != Job::Pairing || command.session != jobSession_) {
    return;
  }
  BluetoothEvent event;
  switch (command.type) {
    case BluetoothCommand::Type::Pair:
      event.type   = BluetoothEvent::Type::Select;
      event.number = command.candidate;
      strlcpy(event.ref, command.ref.c_str(), sizeof(event.ref));
      break;
    case BluetoothCommand::Type::Confirm:
      event.type     = BluetoothEvent::Type::Confirm;
      event.accepted = command.accept;
      break;
    default:
      event.type = BluetoothEvent::Type::Cancel;
      break;
  }
  stack_.post(event);
}

void BluetoothManager::cancelJob() {
  BluetoothEvent event;
  event.type = BluetoothEvent::Type::Cancel;
  stack_.post(event);
}

void BluetoothManager::forget(const std::string& ref) {
  const std::vector<KnownDevice>& devices = store_.all();
  const bool listed =
      std::any_of(devices.begin(), devices.end(),
                  [&ref](const KnownDevice& d) { return ref == d.ref; });
  if (listed) {
    if (!store_.remove(ref)) {
      return;  // still stored, so no confirmation: the server will ask again
    }
    cleanupTried_ = false;
    ESP_LOGI(TAG, "device %s forgotten.", ref.c_str());
  }
  // One that is not listed is confirmed as well: the server wants it gone, it is.
  if (std::find(removedUnsent_.begin(), removedUnsent_.end(), ref) ==
      removedUnsent_.end()) {
    removedUnsent_.push_back(ref);
  }
}

// ---- Results ----------------------------------------------------------------

void BluetoothManager::collect() {
  if (job_ == Job::None) {
    return;
  }
  if (worker_.busy()) {
    if (job_ == Job::Pairing) {
      PairingReport report = pairing_.report();
      // The final states wait for collectPairing(): a pairing counts only once it
      // is in the store.
      const bool underWay = report.state == PairingReport::State::Scanning ||
                            report.state == PairingReport::State::Pairing ||
                            report.state == PairingReport::State::Code;
      if (underWay && report.session == jobSession_ &&
          report.revision != outgoing_.revision) {
        // A step forward is urgent, one more entry in the list is not.
        if (report.state != outgoing_.state) {
          nextPublishUs_ = 0;
        }
        outgoing_       = std::move(report);
        outgoingUnsent_ = true;
      }
    }
    return;
  }

  const Job ended = job_;
  job_            = Job::None;
  switch (ended) {
    case Job::Search:
      collectSearch();
      break;
    case Job::Pairing:
      collectPairing();
      break;
    case Job::Cleanup:
      if (cleanupOk_) {
        store_.cleanupDone();
      }
      break;
    case Job::None:
      break;
  }
}

void BluetoothManager::collectSearch() {
  switch (searchOutcome_) {
    case PresenceSearch::Outcome::Completed: {
      // A device may have been removed while the search was running.
      std::vector<std::string> present;
      for (const KnownDevice& device : store_.all()) {
        if (std::find(searchFound_.begin(), searchFound_.end(), device.ref) !=
            searchFound_.end()) {
          present.push_back(device.reference());
        }
      }
      if (!store_.empty()) {
        reporter_.recordSearch(searchTrigger_, present);
      }
      break;
    }
    case PresenceSearch::Outcome::Cancelled:
      scheduler_.noteCancelled(searchTrigger_);
      break;
    case PresenceSearch::Outcome::Failed:
      // Not recorded as "nobody found": that would raise a red alert about the
      // people when it is the radio that failed.
      ESP_LOGE(TAG, "search impossible - the radio did not start.");
      break;
  }
}

void BluetoothManager::collectPairing() {
  PairingReport report = pairing_.report();
  awakeUntilUs_ = esp_timer_get_time() +
                  static_cast<int64_t>(pairingLingerMs_) * kUsPerMs;
  if (report.state == PairingReport::State::None) {
    outgoing_       = PairingReport();
    outgoingUnsent_ = false;
    return;  // called off from the dashboard, which knows
  }
  if (report.state == PairingReport::State::Paired &&
      !store_.add(report.device)) {
    ESP_LOGE(TAG, "paired, but the device could not be stored.");
    report.state   = PairingReport::State::Failed;
    report.failure = PairingReport::Failure::Other;
  }
  outgoing_       = std::move(report);
  outgoingUnsent_ = true;
  nextPublishUs_  = 0;
}

// ---- Starting ---------------------------------------------------------------

void BluetoothManager::startNext(const BluetoothSettings& settings,
                                 const MotionTracker&     motion) {
  // Asked every time, also while busy: this is how the scheduler notices that the
  // car has started or stopped.
  SearchTrigger trigger   = SearchTrigger::Interval;
  const bool    searchDue = scheduler_.isDue(settings, motion, trigger);

  if (job_ != Job::None) {
    return;
  }
  if (!requestedSession_.empty()) {
    startPairing();
  } else if (store_.cleanupPending() && !cleanupTried_) {
    startCleanup();
  } else if (searchDue && !store_.empty()) {
    startSearch(trigger, settings.searchSeconds());
  }
}

void BluetoothManager::startPairing() {
  const std::string session = std::move(requestedSession_);
  requestedSession_.clear();

  PairingReport refusal;
  refusal.session = session;
  refusal.state   = PairingReport::State::Failed;
  refusal.failure = PairingReport::Failure::Limit;

  if (!store_.full()) {
    // Emptied here, not by the job: a choice made a moment later must not be lost.
    stack_.clearEvents();
    jobSession_                          = session;
    const std::vector<KnownDevice> known = store_.all();
    if (worker_.start([this, session, known]() { pairing_.run(session, known); })) {
      job_ = Job::Pairing;
      return;
    }
    refusal.failure = PairingReport::Failure::Other;
  }
  outgoing_       = refusal;
  outgoingUnsent_ = true;
  nextPublishUs_  = 0;
}

void BluetoothManager::startCleanup() {
  cleanupTried_ = true;
  cleanupOk_    = false;
  cleanupKeep_  = store_.all();
  stack_.clearEvents();
  if (worker_.start([this]() { cleanUp(); })) {
    job_ = Job::Cleanup;
  }
}

void BluetoothManager::cleanUp() {
  if (cleanupKeep_.empty()) {
    cleanupOk_ = vault_.wipe();
    return;
  }

  vault_.restore();
  if (stack_.up(BluetoothStack::Mode::Searching)) {
    const std::vector<KnownDevice>& keep = cleanupKeep_;
    const auto isKept = [&keep](KnownDevice::Method     method,
                                const BluetoothAddress& address) {
      return std::any_of(keep.begin(), keep.end(),
                         [&](const KnownDevice& device) {
                           return device.method == method &&
                                  device.address == address;
                         });
    };
    for (const BluetoothAddress& address : stack_.classicBonds()) {
      if (!isKept(KnownDevice::Method::Classic, address)) {
        stack_.removeBond(BluetoothTransport::Classic, address);
      }
    }
    for (const BleBond& bond : stack_.bleBonds()) {
      if (!isKept(KnownDevice::Method::BleBonded, bond.address)) {
        stack_.removeBond(BluetoothTransport::Ble, bond.address);
      }
    }
    // Erasing is asynchronous and reports nothing we could wait for.
    vTaskDelay(pdMS_TO_TICKS(1000));
    cleanupOk_ = true;
  }
  stack_.down();
  cleanupOk_ = cleanupOk_ && vault_.save();
}

void BluetoothManager::startSearch(SearchTrigger trigger, uint32_t seconds) {
  scheduler_.noteStarted();
  searchTrigger_ = trigger;
  searchOutcome_ = PresenceSearch::Outcome::Failed;
  stack_.clearEvents();

  const std::vector<KnownDevice> devices = store_.all();
  if (worker_.start([this, devices, seconds]() {
        searchOutcome_ = search_.run(devices, seconds, searchFound_);
      })) {
    job_ = Job::Search;
  }
}

// ---- Reporting --------------------------------------------------------------

void BluetoothManager::publishPending() {
  if (!mqtt_.isConnected() || esp_timer_get_time() < nextPublishUs_) {
    return;
  }

  bool failed = false;
  if (outgoingUnsent_) {
    outgoingUnsent_ = !reporter_.publishPairing(outgoing_);
    failed          = outgoingUnsent_;
  }
  while (!failed && !removedUnsent_.empty()) {
    failed = !reporter_.publishRemoved(removedUnsent_.front());
    if (!failed) {
      removedUnsent_.erase(removedUnsent_.begin());
    }
  }
  nextPublishUs_ = esp_timer_get_time() +
                   (failed ? kPublishRetryUs
                           : (outgoing_.state == PairingReport::State::Scanning
                                  ? kScanReportPeriodUs
                                  : 0));
}

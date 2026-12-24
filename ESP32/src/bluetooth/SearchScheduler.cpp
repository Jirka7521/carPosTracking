#include "bluetooth/SearchScheduler.h"

#include "esp_attr.h"
#include "esp_sleep.h"
#include "esp_timer.h"

namespace {

// See MotionTracker for the same arrangement. The record is consumed by begin().
constexpr uint32_t kRtcMagic = 0x42545331;  // "BTS1"

RTC_DATA_ATTR uint32_t rtcMagic     = 0;
RTC_DATA_ATTR int64_t  rtcElapsedMs = 0;

constexpr int64_t kUsPerMs = 1000LL;
constexpr int64_t kUsPerS  = 1000000LL;

}  // namespace

SearchScheduler::SearchScheduler()
    : active_(false),
      resumed_(false),
      dueNow_(false),
      dueTrigger_(SearchTrigger::Interval),
      everStarted_(false),
      lastStartUs_(0) {}

void SearchScheduler::begin() {
  if (rtcMagic == kRtcMagic &&
      esp_sleep_get_wakeup_cause() == ESP_SLEEP_WAKEUP_TIMER) {
    resumed_     = true;
    everStarted_ = true;
    lastStartUs_ = esp_timer_get_time() - rtcElapsedMs * kUsPerMs;
  }
  rtcMagic = 0;
}

bool SearchScheduler::isDue(const BluetoothSettings& settings,
                            const MotionTracker&     motion,
                            SearchTrigger&           trigger) {
  const bool wasActive = active_;
  active_ = settings.enabled() &&
            (motion.isMoving() ||
             (motion.isChecking() && motion.startedByAccelerometer()));
  if (!active_) {
    dueNow_  = false;
    resumed_ = false;
    return false;
  }

  if (!wasActive) {
    // The same trip goes on after a timed sleep; anything else is a new start.
    if (!resumed_) {
      dueNow_     = true;
      dueTrigger_ = motion.startedByAccelerometer()
                        ? SearchTrigger::Accelerometer
                        : SearchTrigger::Interval;
    }
    resumed_ = false;
  }

  if (!dueNow_ && msUntilNext(settings) == 0) {
    dueNow_     = true;
    dueTrigger_ = SearchTrigger::Interval;
  }
  trigger = dueTrigger_;
  return dueNow_;
}

void SearchScheduler::noteStarted() {
  dueNow_      = false;
  everStarted_ = true;
  lastStartUs_ = esp_timer_get_time();
}

void SearchScheduler::noteCancelled(SearchTrigger trigger) {
  dueNow_     = true;
  dueTrigger_ = trigger;
}

int64_t SearchScheduler::msUntilNext(const BluetoothSettings& settings) const {
  if (!active_) {
    return -1;
  }
  if (dueNow_ || !everStarted_) {
    return 0;
  }
  const int64_t leftUs =
      lastStartUs_ + static_cast<int64_t>(settings.intervalSeconds()) * kUsPerS -
      esp_timer_get_time();
  return leftUs > 0 ? leftUs / kUsPerMs : 0;
}

void SearchScheduler::prepareForSleep(uint32_t sleepMs) {
  // Parked, nothing carries over: the next movement is a new start. Without a
  // record the next wake also starts anew, which is right for a search that is due
  // but has not run.
  if (!active_ || !everStarted_ || dueNow_) {
    rtcMagic = 0;
    return;
  }
  rtcMagic     = kRtcMagic;
  rtcElapsedMs = (esp_timer_get_time() - lastStartUs_) / kUsPerMs +
                 static_cast<int64_t>(sleepMs);
}

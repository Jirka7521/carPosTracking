#pragma once
#include <cstddef>
#include <cstdint>

#include "driver/spi_common.h"
#include "driver/uart.h"

// =============================================================================
//  Config.example.h  -  Committed template (NO secrets).
// -----------------------------------------------------------------------------
//  This is the version-controlled template for `Config.h`. The real `Config.h`
//  holds your private WiFi credentials and is git-ignored so it never reaches
//  GitHub.
//
//  First-time setup:
//      cp src/config/Config.example.h src/config/Config.h
//  then open Config.h and fill in kWifiSsid / kWifiPassword.
//
//  Keep this template free of real credentials.
// =============================================================================

namespace config {

// -----------------------------------------------------------------------------
//  UART wiring between the ESP32 and the SIM7000G modem.
//  These are the factory pin assignments for the T-SIM7000G board. UART0 is
//  intentionally avoided because it is used by the USB serial console.
// -----------------------------------------------------------------------------
constexpr uart_port_t kModemUartPort = UART_NUM_1;  // Hardware UART peripheral
constexpr int         kModemTxPin    = 27;          // ESP32 TX  -> modem RX
constexpr int         kModemRxPin    = 26;          // ESP32 RX  <- modem TX
constexpr int         kModemBaudRate = 9600;        // SIM7000G default baud

// Baud rates tried, in order, when the modem does not answer at kModemBaudRate.
constexpr int    kModemBaudCandidates[]  = {115200, 9600, 57600, 38400, 19200};
constexpr size_t kModemBaudCandidateCount =
    sizeof(kModemBaudCandidates) / sizeof(kModemBaudCandidates[0]);

// -----------------------------------------------------------------------------
//  Power control pin.
//  PWRKEY toggles the whole modem on/off. On the T-SIM7000G it idles HIGH and
//  is pulsed LOW to switch the modem state.
// -----------------------------------------------------------------------------
constexpr int kModemPwrKeyPin = 4;

// PWRKEY polarity as seen *from the ESP32*, which is not the same across board
constexpr bool kModemPwrKeyActiveLow = true;

// -----------------------------------------------------------------------------
//  Which satellite constellations to use.
//  The SIM7000G can fuse several systems at once for a faster, more accurate
//  fix. GPS is always enabled by the modem and cannot be turned off.
// -----------------------------------------------------------------------------
constexpr bool kEnableGps     = true;   // USA  (always on, kept for clarity)
constexpr bool kEnableGlonass = true;   // Russia
constexpr bool kEnableBeidou  = true;   // China
constexpr bool kEnableGalileo = true;   // Europe

// -----------------------------------------------------------------------------
//  Debugging.
//  Set this to `true` to print, on every read, the full decoded fix plus the
//  number of satellites seen per constellation. Set to `false` for silent,
//  production operation (the print code is then removed by the optimiser).
// -----------------------------------------------------------------------------
constexpr bool kGnssDebug = true;

// -----------------------------------------------------------------------------
//  Timing knobs.
// -----------------------------------------------------------------------------
constexpr uint32_t kSatelliteScanMs = 3000;  // How long to listen to NMEA when
                                             // counting satellites

// How long to keep asking the engine for a position before giving up on this
// cycle, and how long to pause between those AT+CGNSINF polls. The timeout
// matters most when kDefaultSleepBetweenSends is on: after a full modem
// power-down every wake-up is a cold start, which can legitimately take a
// couple of minutes under a poor sky view. Without a bound the device would sit
// awake forever in a tunnel or a garage, draining exactly the battery the sleep
// was meant to save.
//
// The timeout is a runtime setting (`fix_timeout_s`) - this value is only the
// DEFAULT for a device that has never received a config message. The poll step
// stays compile-time: it is a property of how fast the modem answers, not
// something an operator has any reason to tune from a dashboard.
constexpr uint32_t kFixAcquireTimeoutSeconds = 180;
constexpr uint32_t kFixPollStepMs            = 2000;

// What happens when the modem / GNSS engine cannot be brought up at boot (wiring,
// power, a wedged modem). The device reports an "error" status (detail
// "gnss_init" - see "Status messages" below), deep-sleeps this long, and tries
// the whole boot again. Without it a failed init used to halt the firmware awake
// and doing nothing until the pack ran flat. A retry costs one boot's worth of
// energy; a few minutes is long enough not to drain the pack in a fault loop.
constexpr uint32_t kGnssInitRetrySleepMinutes = 10;

// -----------------------------------------------------------------------------
//  Averaged position reports.
//
//  A single GNSS solution carries several metres of noise, and the FIRST
//  solution after a lock is the least settled of all - the receiver is still
//  converging when it first declares a fix. Publishing that one reading is what
//  makes a parked car's track wander.
//
//  With averaging on, every report is built from four positions instead of one:
//  the fix the acquisition returned is discarded, and the next
//  kFixAverageSampleCount readings are averaged into the position that gets
//  published (and stored on the card). See FixAverager.
//
//  kFixAverageStepMs is the gap between those readings and should not go below
//  1000: the modem solves at 1 Hz, so a faster poll simply returns the same
//  solution again - which the averager then skips, leaving fewer samples in the
//  mean. The burst costs kFixAverageSampleCount * kFixAverageStepMs of awake
//  time per cycle (~3 s by default), and never more: a reading that comes back
//  without a fix is skipped rather than retried.
//
//  Set kFixAverageEnabled to `false` to publish the raw acquisition fix as
//  before; the burst is then compiled out entirely.
// -----------------------------------------------------------------------------
constexpr bool     kFixAverageEnabled     = true;
constexpr uint8_t  kFixAverageSampleCount = 3;
constexpr uint32_t kFixAverageStepMs      = 1000;

// -----------------------------------------------------------------------------
//  ADXL345 accelerometer (GY-291) over I2C.
//
//  A 3-axis accelerometer wired to the ESP32's I2C bus. With the
//  breakout's CS tied to 3V3 and SDO to GND it answers on I2C address 0x53. Each
//  position report carries the raw instantaneous X/Y/Z acceleration in g.
//
//  Set kAdxlEnabled to `false` to skip the sensor entirely; the driver is then
//  compiled out and the accel fields are simply absent from the payload.
//
//  INT1 (GPIO32) is the motion-wake line - the activity interrupt that wakes a
//  sleeping device when the car starts moving; see "Motion wake" at the end of
//  this file. INT2 (GPIO34) is wired but unused.
// -----------------------------------------------------------------------------
constexpr bool kAdxlEnabled = true;

constexpr int      kI2cSdaPin      = 21;      // ESP32 SDA -> ADXL345 SDA
constexpr int      kI2cSclPin      = 22;      // ESP32 SCL -> ADXL345 SCL
constexpr uint32_t kI2cClockHz     = 400000;  // 400 kHz fast-mode I2C
constexpr uint8_t  kAdxlI2cAddress = 0x53;    // CS->3V3, SDO->GND

// The two interrupt outputs. INT1 carries the activity interrupt for the motion
// wake (kMotionWakePin); INT2 is still unused. INT2 sits on 34 rather than the 33
// it used to, because GPIO33 is the only free pin with an internal pull-up AND
// RTC capability, which is what the power switch needs - and the ADXL drives its
// INT pins push-pull, so a switch sharing 33 would have read "closed" forever.
//
// Neither needs a pull resistor: the sensor drives them, it does not open-drain
// them. 34 is input-only, which is all an interrupt line ever is.
constexpr int kAdxlInt1Pin = 32;  // motion wake; RTC-capable, so ext1 wakes on it
constexpr int kAdxlInt2Pin = 34;  // reserved; input-only, awake-time use only

// -----------------------------------------------------------------------------
//  Peak accelerometer readings.
//
//  A report normally carries ONE instantaneous accelerometer sample - at a
//  60 s interval, one reading a minute. That says almost nothing about
//  what the car did: braking, cornering and potholes all happen *between* two
//  reports and are simply never seen.
//
//  Set kAccelPeakEnabled to `true` and a small background task samples the
//  sensor every kAccelSampleIntervalMs, keeping a running PER-AXIS maximum. The
//  ordinary position report then carries that maximum instead of a single live
//  reading, and the window restarts. Nothing extra is published and nothing
//  extra is queued - it is the same one report per interval as always.
//
//  Memory is O(1): one sample is kept, never a list, so the interval can be as
//  long as you like.
//
//  Two honest caveats:
//    * The three axes are tracked INDEPENDENTLY, so the reported triple can be
//      assembled from three different moments and is not a reading that ever
//      occurred. Anything deriving a magnitude from it (the dashboard does) will
//      read high.
//    * At kAccelSampleIntervalMs = 500 you see one sample in fifty - the ADXL345
//      free-runs at 100 Hz - so most short transients are still missed. 100 ms
//      is the value actually worth using if you care about catching events; it
//      costs one extra I2C read per 100 ms and nothing else. 500 matches the
//      pack sampler's cadence (kBatteryWindowSampleMs) so the two onboard
//      sensors are read at the same rate.
//
//  Note the sensor runs in its +/-2 g range, so a peak clips there. Braking
//  (~0.8 g) and cornering (~0.5 g) are fine; a sharp pothole will saturate.
//
//  Requires kAdxlEnabled. With this `false` the task is never created and the
//  report carries a live reading exactly as before.
// -----------------------------------------------------------------------------
constexpr bool     kAccelPeakEnabled      = false;
constexpr uint32_t kAccelSampleIntervalMs = 500;

// -----------------------------------------------------------------------------
//  Battery monitor (single-cell Li-ion pack, incl. 1S parallel packs).
//
//  The pack percentage is read from the modem's AT+CBC (no extra ADC wiring) and
//  mapped to 0-100 % through a Li-ion discharge curve (see BatteryMonitor.cpp).
//  Charging is detected on GPIO35: the board's charger
//  pulls that pin to ~0 while charging, so when its ADC reads below
//  kBatteryChargeAdcThreshold the monitor reports the sentinel percent = 0, which
//  the API/FE render as "charging".
//
//  Set kBatteryEnabled to `false` to skip the monitor; the battery field is then
//  absent from the payload.
// -----------------------------------------------------------------------------
constexpr bool kBatteryEnabled = true;

constexpr int kBatteryChargeSensePin     = 35;   // ADC1_CH7, input-only
constexpr int kBatteryChargeAdcThreshold = 200;  // raw counts; below => charging

// Outer clamps for the Li-ion state-of-charge curve: at or below kBatteryEmptyMv
// reads 1 %, at or above kBatteryFullMv reads 100 %, and the curve shapes
// everything in between. They bracket a single Li-ion cell's usable range; the
// result is clamped to 1..100 so that 0 stays an unambiguous "charging" sentinel.
constexpr uint32_t kBatteryEmptyMv = 3300;  // ~0 %
constexpr uint32_t kBatteryFullMv  = 4200;  // ~100 %

// -----------------------------------------------------------------------------
//  Battery measurement (the published battery_pct).
//
//  BatteryMonitor above owns the charge DETECTION and the AT+CBC fallback. This
//  block configures the measuring path: BatteryWindowSampler reads the pack
//  through the on-board divider for the whole time the device is awake, and
//  BatteryMethods trims that window of outliers, takes its median and scores it
//  with a piecewise Li-ion curve. BatteryReporter then turns that into the
//  payload's battery_pct.
//
//  The method is not arbitrary. It was chosen by logging five voltage sources
//  and three state-of-charge models side by side against a real pack; the
//  calibrated MEDIAN scored with the curve tracked it best, and it is the only
//  one the firmware still computes.
//
//  ⚠ GPIO35 means two different things in this firmware, and both are correct:
//  BatteryMonitor reads it as a CHARGING flag (the charger pulls it to ~0), while
//  this path reads it as VBAT through the on-board divider. On the T-SIM7000G
//  that pin is cut off from the cell whenever USB power is connected (LilyGO
//  issue #128) - which is exactly why the ADC reads ~0 on USB while the modem's
//  AT+CBC keeps answering (with the charger rail, not the cell).
// -----------------------------------------------------------------------------

// The pack sense pin. This is the SAME pin as kBatteryChargeSensePin above -
// see the warning in this block's banner.
constexpr int kBatteryVbatSensePin = 35;  // ADC1_CH7, pack voltage (divided)

// On-board divider ratio: the measured voltage is multiplied back up by this.
constexpr float kBatteryDividerRatio = 2.0f;

// How often the pack is sampled.
//
// The cadence exists because of one problem. Under a SIM7000 transmit burst
// (~2 A) or a WiFi publish, VBAT sags for a few tens of milliseconds.
// Conversions taken back to back finish in MICROSECONDS, so a sag that coincides
// with them drags EVERY sample down together - and neither an average nor a
// median can reject what all the samples share. Spreading the conversions out
// puts them on both sides of such a burst instead of inside one, which is what
// turns the sag into a minority the outlier filter below can delete.
//
// BatteryWindowSampler spreads them as far as they go: one conversion every
// half second on its own task, from the moment the ADC comes up until the report
// is assembled. That covers the modem power-on, the MQTT connect and the whole
// fix hunt - the moments the rail actually moves - and it costs NO awake time,
// because it runs while the device is waiting for something else anyway. The
// interval is quantised to the FreeRTOS tick (10 ms by default), so keep it a
// multiple of 10.
//
// A long acquire is not a problem for it: once its reservoir is full
// (BatteryWindowSampler::kMaxSamples, about two minutes at this cadence) it
// keeps every second conversion instead, doubling again as needed, so a
// three-minute hunt is still summarised across its whole span in fixed memory.
constexpr uint32_t kBatteryWindowSampleMs = 500;

// How far a sample may sit from the window median before it is thrown away,
// counted in median absolute deviations. Measuring against the window's OWN
// spread rather than a fixed millivolt threshold is what keeps this free of
// per-board tuning: a quiet pack keeps a tight window, a noisy one widens it by
// itself.
//
// 3 is the conventional choice - it keeps essentially all of a clean window and
// still cuts a transmit droop, which lands far outside it. Lower it to 2 to
// reject harder, but watch that the "too few survivors" fallback in
// BatteryMethods is not then firing every cycle.
constexpr uint32_t kBatteryOutlierMadFactor = 3;

// Below this the ADC path is treated as having no battery in front of it, and
// the reading is reported as absent rather than as a flat pack. This is the USB
// case above: the pin reads ~0, not a low cell.
constexpr uint32_t kBatteryNoReadingMv = 2000;

// Set this to `false` to publish BatteryMonitor's own AT+CBC figure instead of
// the measurement above - a one-line rollback if the ADC path ever drifts.
constexpr bool kBatteryReportFromMethods = true;

// -----------------------------------------------------------------------------
//  Charger-disconnect report.
//
//  While the charger is connected the pack is INVISIBLE - on the T-SIM7000G the
//  sense pin is cut off from the cell whenever USB power is present (LilyGO
//  issue #128) - so the first true battery reading of a trip only exists once the
//  charger comes off. A cycle that got a position publishes that reading by
//  itself; a cycle that did NOT publishes nothing at all, and on a car parked
//  indoors the next lock may never come.
//
//  So on the disconnect edge, and only when this cycle found no position, the
//  firmware spends one more acquire chasing one. If that also comes back empty
//  nothing is published and the next cycle carries on as usual.
//
//  0 disables the extra attempt entirely.
// -----------------------------------------------------------------------------
constexpr uint32_t kUnplugFixTimeoutSeconds = 60;

// -----------------------------------------------------------------------------
//  Low-battery cut-off.
//
//  Below kLowBatteryCutoffMv the device reports a "battery low" status, powers
//  everything down and deep-sleeps, waking every kLowBatteryRecheckMinutes only
//  to measure the pack - no WiFi, no modem, no MQTT on those wakes. It starts up
//  again once the pack reads kLowBatteryResumeMv or more, or the charger is
//  connected (the pack then reads as absent, which always counts as "go").
//
//  The two thresholds are a hysteresis: a pack relieved of the modem's load
//  bounces back a little, so one threshold would restart, sag and stop in a
//  loop. Both are measured by the same calibrated median as battery_pct (see
//  "Battery measurement" above). The values below are starting points with a
//  margin over the cell's protection cut-off - calibrate them on your pack.
//
//  Set kLowBatteryCutoffEnabled to false to restore the old behaviour: run until
//  the pack browns out.
// -----------------------------------------------------------------------------
constexpr bool     kLowBatteryCutoffEnabled  = true;
constexpr uint32_t kLowBatteryCutoffMv       = 3450;  // stop below this
constexpr uint32_t kLowBatteryResumeMv       = 3650;  // start again at/above this
constexpr uint32_t kLowBatteryRecheckMinutes = 30;

static_assert(kLowBatteryResumeMv > kLowBatteryCutoffMv,
              "the resume threshold must sit above the cut-off (hysteresis)");
static_assert(kLowBatteryCutoffMv > kBatteryNoReadingMv,
              "a cut-off at or below the no-reading level could never fire");
static_assert(kLowBatteryRecheckMinutes > 0,
              "a zero re-check would wake the device continuously");

// -----------------------------------------------------------------------------
//  WiFi (station mode).
//
//  ⚠ SECRETS: fill kWifiSsid / kWifiPassword in your local Config.h only. Leave
//  them blank here in the committed template.
//
//  Set kWifiEnabled to `false` to skip WiFi entirely; the connect code is then
//  removed by the optimiser and the SSID/password below are ignored.
// -----------------------------------------------------------------------------
constexpr bool kWifiEnabled = true;

constexpr char kWifiSsid[]     = "";  // <-- your network name (set in Config.h)
constexpr char kWifiPassword[] = "";  // <-- your network password (set in Config.h)

// How long to wait for an IP address before giving up a connection attempt, and
// how many times to retry the association before reporting failure.
constexpr uint32_t kWifiConnectTimeoutMs = 15000;
constexpr int      kWifiMaxRetries       = 5;

// After the burst of kWifiMaxRetries fast retries fails, keep trying to
// reconnect in the background at this interval until an IP is obtained.
constexpr uint32_t kWifiReconnectIntervalMs = 30000;

// -----------------------------------------------------------------------------
//  MQTT broker.
//
//
//  The broker URI scheme decides the transport AND whether the hop is TLS:
//      wss://host:port/path   encrypted MQTT-over-WebSocket  (recommended)
//      ws://host:port/path    plain MQTT-over-WebSocket
//      mqtts://host:port      encrypted MQTT-over-TCP
//      mqtt://host:port       plain MQTT-over-TCP
//
//  ⚠ SECRET: put kMqttPassword in your local Config.h only; leave it blank in
//  this committed template.
// -----------------------------------------------------------------------------
constexpr bool kMqttEnabled = true;

// Full broker URI. Build it from your host, port and (for WebSocket) path.
constexpr char kMqttBrokerUri[] = "url for mqtt broker";  // <-- set in Config.h, leave blank here

// Broker login. Username is not secret; the password is (keep it in Config.h).
constexpr char kMqttUsername[] = "admin";
constexpr char kMqttPassword[] = "";  // <-- set in Config.h, leave blank here

// MQTT client id shown in the broker's logs.
constexpr char kMqttClientId[] = "GNSSXX";

// How long publishConfirmed() waits for the broker's QoS-2 delivery ack before
// treating a publish as failed. A fix (or a whole burst) is only removed from
// the SD queue once this ack arrives, so it must be comfortably longer than a
// normal round-trip to the broker over the (possibly slow) cellular/WiFi link.
constexpr uint32_t kMqttPublishAckTimeoutMs = 8000;

// MQTT keep-alive, in seconds. Besides keeping the session open it decides how
// fast a dead device is noticed: the broker waits 1.5x this before it drops a
// silent session and publishes its Last Will ("connection lost" - see "Status
// messages" below). 60 s means about 90 s. Must not exceed the broker's
// max_keepalive (120 in Container/MQTTBroker), or the CONNECT is refused.
constexpr uint16_t kMqttKeepaliveSeconds = 60;

// -----------------------------------------------------------------------------
//  Telemetry topic + device identity.
//  The single place the publish path is defined (matches the desktop tools).
// -----------------------------------------------------------------------------
constexpr char kDeviceId[]       = "GNSSXX";
constexpr char kTelemetryTopic[] = "devices/GNSSXX";

// -----------------------------------------------------------------------------
//  Status messages & Last Will (device -> broker -> API).
//
//  The device reports what happens to it, and the broker says it for the device
//  when it cannot:
//
//      online           on every new connection; the first one of a boot also
//                       carries the reset reason (a crash, watchdog or
//                       brown-out shows up on the dashboard this way)
//      offline + reason just before every deep sleep: "sleep" (with how long),
//                       "sleep_no_motion" (parked, motion wake armed),
//                       "power_off", "battery_low" or "error" (with a detail)
//      wake + reason    once per wake from deep sleep: "timer",
//                       "accelerometer" or "power_switch"
//      motion + reason  every step of the motion-wake state machine: "checking",
//                       "activity", "motion_on", "moving", "no_motion",
//                       "stopped", "motion_off"
//      bluetooth +      one search for known Bluetooth devices: "found" (and which)
//      reason           or "not_found" - see "Known Bluetooth devices" below
//      Last Will        "connection_lost" - published BY THE BROKER when the
//                       session dies without a clean DISCONNECT (crash, power
//                       loss, lost link), about 1.5x kMqttKeepaliveSeconds later
//
//  Each is end-to-end encrypted exactly like a fix, so the broker still sees
//  only ciphertext. "online" is live-only - it is about the connection it rides
//  on. offline / wake / motion are things that HAPPENED: out of range they are
//  kept on the SD card (kSdEventQueueFilePath) and sent, oldest first, as soon
//  as the link is back, so a trip made away from WiFi still has its history.
//  They leave the card on the broker's QoS-2 ack; there is no API ack for them.
//
//  ⚠ The broker ACL must grant this device WRITE on the topic below BEFORE this
//  firmware is flashed: Mosquitto checks the will topic against the write ACL.
//  Set kStatusReportsEnabled to false to send none of this (and set no will).
// -----------------------------------------------------------------------------
constexpr bool kStatusReportsEnabled = true;

constexpr char kStatusTopic[] = "devices/GNSSXX/status";

// How long one status publish may wait for the broker's QoS-2 ack. Short on
// purpose: an offline message sits directly in front of a deep sleep, and a link
// that cannot confirm it within a few seconds is not going to.
constexpr uint32_t kStatusPublishTimeoutMs = 3000;

// Where offline / wake / motion events wait while the broker is out of reach -
// sealed envelopes, one per line, exactly like the fix queue (and with no more
// readable on the card than it has). Drained in bursts of kSdMaxBurstFixes,
// paced by kBacklogFlushRetryMs and kBacklogFlushBudgetMs like the fix backlog.
constexpr char kSdEventQueueFilePath[] = "/sdcard/events.jsonl";

// Safety cap on that file; past it the oldest events are dropped. A parked car
// with motion wake on logs about four events per wake, ~1 KB each, so the
// default is ~10 MB - days of standby cycles, weeks at typical intervals.
constexpr uint32_t kSdMaxQueuedEvents = 10000;

// -----------------------------------------------------------------------------
//  Remote settings (broker -> device).
//
//  The device subscribes to this topic and expects a small *plaintext* JSON
//  document (it carries no position data, so there is nothing to protect
//  end-to-end; the wss:// hop still encrypts it in transit):
//
//      { "version": 7, "interval_s": 60, "sleep_between": true,
//        "fix_timeout_s": 180, "queue_max_fixes": 20000,
//        "retry_interval_h": 24, "retry_max_age_h": 168 }
//
//      version          server-assigned revision number, echoed back in every
//                       report as settings_version so the dashboard can tell
//                       whether the device is actually running this document
//      interval_s       seconds between position reports
//      sleep_between    power the modem down and deep-sleep the ESP32 in between
//      fix_timeout_s    how long to keep asking for a position before giving up
//                       on the cycle (see kFixAcquireTimeoutSeconds)
//      queue_max_fixes  how many undelivered fixes the SD queue may hold before
//                       the oldest are dropped (see kSdMaxQueuedFixes)
//      retry_interval_h hours between attempts on an API-rejected fix
//      retry_max_age_h  give up on a rejected fix older than this (0 = never)
//      config_check_s   how often an AWAKE device asks the broker to re-send
//                       this document (a backstop - see kDefaultConfigCheckSeconds)
//      motion           the motion-wake block: { "enabled", "threshold_mg",
//                       "speed_kmph", "wake_wait_s", "stop_wait_s", "moving": {
//                       interval_s, sleep_between and fix_timeout_s again, for
//                       while the car is driving } } - the queue, retry and
//                       config_check_s keys are shared by both modes. See
//                       "Motion wake" at the end of this file
//
//  Every key is optional: the decoder merges what it finds into the settings
//  already in force, so a document carrying only "interval_s" changes only that.
//  That is what keeps this device compatible with an older, two-key publisher.
//
//  ⚠ PUBLISH THIS MESSAGE WITH THE RETAIN FLAG SET. When sleep_between is on the
//  device is only online for a few seconds per cycle, so it will essentially
//  never catch a live publish - it relies on the broker replaying the retained
//  message the instant it subscribes. See the README.
//
//  Whatever arrives is validated, clamped to the bounds below, and cached on the
//  SD card (kSdSettingsFilePath) so the last known-good configuration survives a
//  reboot with no network. The defaults below are only used by a device that has
//  never successfully received a config message.
// -----------------------------------------------------------------------------
constexpr char kConfigTopic[] = "devices/GNSSXX/config";

// How long to wait, after starting the MQTT client, for the broker to replay the
// retained config before getting on with the first position report. This window
// has to cover the TCP connect and the TLS handshake as well as the delivery
// itself, so it is a good deal longer than the message alone would need. A
// timeout is not fatal - we simply carry on with the cached settings.
constexpr uint32_t kConfigFetchTimeoutMs = 8000;

// -----------------------------------------------------------------------------
//  Device-side profile scheduling.
// -----------------------------------------------------------------------------
//  The dashboard lets a device be given named PROFILES (a set of the seven
//  settings above) and weekly RULES that switch between them - "Night" from
//  22:00, "Weekend" all Saturday, and so on.
//
//  That used to be evaluated entirely on the server, which republished a new
//  config document whenever the winning profile changed. It worked, but it meant
//  a tracker only ever changed profile while the broker could reach it - and a
//  car in an underground garage overnight is exactly the case a low-power
//  profile exists for.
//
//  So the whole schedule is now published, retained, to the topic below as one
//  JSON "bundle" (see ScheduleCodec for the format). The device caches it on the
//  card, evaluates it against its own GNSS-seeded clock, and switches on its
//  own. The server still evaluates the same rules, but only to CHECK the profile
//  slot the device reports in every fix, and it corrects the device - through the
//  ordinary config topic above - when the two genuinely disagree.
//
//  ⚠ PUBLISH THIS MESSAGE WITH THE RETAIN FLAG SET, for the same reason as the
//  config topic: a sleeping device is almost never online for a live publish.
//
//  Set kScheduleEnabled to false to compile the whole thing out. The device then
//  behaves exactly as it did before this existed - it runs whatever the config
//  topic last told it - which is also what happens at runtime whenever the
//  schedule is disabled, absent, or the clock is not trustworthy.
// -----------------------------------------------------------------------------
constexpr bool kScheduleEnabled = true;

constexpr char kScheduleTopic[] = "devices/GNSSXX/schedule";

// Caps on one bundle. These mirror ScheduleRules.MaxProfilesPerDevice and
// MaxRulesPerDevice in the API - the server will not create more than this, and
// a document that somehow carries more is rejected whole rather than truncated,
// because half a schedule resolves to confidently wrong answers.
//
// Sizing: a profile is ~150 bytes of JSON and a rule ~55, so a full bundle is
// under 4 KB. MqttClient reassembles a payload larger than its RX buffer, and
// that buffer is sized to take a bundle in one piece.
constexpr uint32_t kMaxScheduleProfiles = 12;
constexpr uint32_t kMaxScheduleRules    = 32;

// Cached copy of the last bundle received, in the clear beside settings.json and
// for the same reason: profiles and windows are a cadence, not a position.
//
// ⚠ Needs long filenames (CONFIG_FATFS_LFN_HEAP in sdkconfig.defaults). With LFN
// off the card mounts fine and every fopen() of this path fails with ENOENT.
constexpr char kSdSchedulePath[] = "/sdcard/schedule.json";

// How long the device may keep evaluating its schedule after the last GNSS fix
// that set its clock, in seconds. Zero means "never expire".
//
// This board has no RTC crystal (sdkconfig selects CONFIG_RTC_CLK_SRC_INT_RC,
// the internal RC oscillator) and no NTP, so a GNSS fix is the only thing that
// can set the clock. ESP-IDF carries the time base across deep sleep, but the RC
// oscillator is temperature-dependent and drifts - minutes per day is realistic.
// Past this window the device stops evaluating windows and falls back to the
// retained config document, letting the server take over. Failing closed is the
// point: a schedule acted on with an hour-wrong clock is worse than no schedule.
constexpr uint32_t kClockTrustSeconds = 86400;  // 24 h

// -----------------------------------------------------------------------------
//  Delivery acknowledgements.
// -----------------------------------------------------------------------------
//  A QoS-2 ack from the broker only proves Mosquitto took the message. It says
//  nothing about whether the API decrypted it, accepted it, and wrote it to the
//  database - so on its own it let a rejected (or never-received) fix be deleted
//  from the SD queue and silently lost.
//
//  With acks on, the API publishes an encrypted verdict per envelope to the topic
//  below, and a fix leaves the card only once it is confirmed stored. Rejected
//  fixes move to the retry file (see the SD section) instead of being dropped.
//
//  Set kAckEnabled to false to restore the old behaviour exactly - useful if the
//  broker ACL is not ready yet, since without a read grant on the ack topic the
//  broker silently delivers nothing and every fix would wait out the timeout.
// -----------------------------------------------------------------------------
constexpr bool kAckEnabled = false;

constexpr char kAckTopic[] = "devices/GNSSXX/ack";

// How long to wait for the API's verdict after the broker has acked the publish.
// This covers the API's decrypt, validate and database write, so it is generous:
// a timeout is not fatal (the fix simply stays queued and is re-sent next cycle,
// which the API dedupes) but it does block the main loop for this long.
constexpr uint32_t kAckTimeoutMs = 10000;

// This device's OWN RSA-3072 PRIVATE key, used to open the acks.
//
// NOTE the direction is the opposite of kReceiverPublicKeyPem: for telemetry we
// hold the receiver's PUBLIC key, but an ack is sealed TO us, so here we hold the
// private half and the server holds only the public one.
//
// Generate the pair yourself - it must never reach the server:
//   openssl genpkey -algorithm RSA -pkeyopt rsa_keygen_bits:3072 -out GNSSXX_ack_private.pem
//   openssl rsa -in GNSSXX_ack_private.pem -pubout -out GNSSXX_ack_public.pem
//   dotnet run -- import-device-key --device GNSSXX --ack-public-pem GNSSXX_ack_public.pem
//
// Then paste the PRIVATE half here in your own Config.h. SECRET: never commit it
// and never fill it in in this example file.
constexpr char kDeviceAckPrivateKeyPem[] = "";

// Defaults for a device with no cached settings and no broker message yet.
// The remaining four defaults are the constants they replace at runtime, and
// live with the subsystem they belong to: kFixAcquireTimeoutSeconds (timing),
// kSdMaxQueuedFixes, kRetryIntervalHours and kRetryMaxAgeHours (microSD).
//
// The interval is the STANDBY one - motion wake is on by default (see "Motion
// wake" below), so this is how often a PARKED car reports. Twenty minutes is a
// heartbeat, not a track: the accelerometer is what notices the car pulling
// away, and the moving set's 30 s takes over from there.
//
// A parked car deep-sleeps between those reports: it is where the tracker
// spends most of its life, and the ADXL345 interrupt wakes it when the car
// moves, so staying awake would buy nothing but a flat battery. The moving
// set keeps its own sleep flag (off) - see "Motion wake" below.
constexpr uint32_t kDefaultSendIntervalSeconds = 1200;
constexpr bool     kDefaultSleepBetweenSends   = true;

// Accepted range for every numeric setting. A broker message outside these
// bounds is clamped rather than rejected, so a typo can never wedge the device
// into a busy-loop (interval 0) or an effectively dead one. The API validates
// against exactly these numbers and answers 400 instead - see the bounds table
// in its README. If you change one here, change it there too.
constexpr uint32_t kMinSendIntervalSeconds = 5;
constexpr uint32_t kMaxSendIntervalSeconds = 86400;  // 24 h

// A fix timeout below the poll step could never see a single reply; the upper
// bound stops a bad config parking a sleeping device awake for hours.
constexpr uint32_t kMinFixTimeoutSeconds = 15;
constexpr uint32_t kMaxFixTimeoutSeconds = 3600;  // 1 h

// The floor keeps a short outage survivable; the ceiling bounds how much of the
// card a runaway backlog may claim - at ~1 KB per sealed envelope this is about
// 100 MB, which is months of queue at any sane reporting interval. It is a
// policy bound, not a technical one: FixQueue carries a head offset, so popping
// costs O(batch) however deep the file gets.
//
// Note the API enforces the same ceiling in a database check constraint, so
// changing it here alone is not enough - see DeviceConfigRules.MaxQueueMaxFixes.
constexpr uint32_t kMinQueueMaxFixes = 100;
constexpr uint32_t kMaxQueueMaxFixes = 100000;

// Retry pacing bounds. The floor of one hour is deliberate: the reject reasons
// that do clear are fixed by a human on the server, so retrying faster would
// only burn power and airtime to be told the same thing.
constexpr uint32_t kMinRetryIntervalHours = 1;
constexpr uint32_t kMaxRetryIntervalHours = 720;  // 30 days

// No floor: 0 is the meaningful "never give up" value. The ceiling is a year.
constexpr uint32_t kMaxRetryMaxAgeHours = 8760;

// How often an AWAKE device asks the broker to re-send the retained config.
//
// This is only a backstop. A config normally arrives by push, within a second,
// because the subscription is already open - and a device that reconnects (or
// wakes from deep sleep) is handed the retained document automatically. What
// this recovers from is a connection that looks alive but delivers nothing,
// which is invisible from this side. A deep-sleeping device ignores it entirely.
//
// The floor of one minute is deliberate: each check is one SUBSCRIBE and one
// wake-up, and a device that did it every few seconds would burn battery
// chasing a message that push would have brought it anyway.
//
// An hour is the default for the same reason. Because the awake interval wait is
// cut into chunks of at most this value, the number sets how often the device
// wakes and puts a SUBSCRIBE on the wire while it is otherwise idle - so a
// shorter check costs battery and airtime on every device, every hour, for ever.
// What it buys is only faster recovery from a half-open socket, because a real
// change already arrives by push within a second and a reconnect replays the
// retained document anyway. Catching a dead-but-open connection within the hour
// is ample for that; a quarter of an hour was four times the cost for no
// practical gain.
constexpr uint32_t kDefaultConfigCheckSeconds = 3600;  // 1 hour
constexpr uint32_t kMinConfigCheckSeconds     = 60;
constexpr uint32_t kMaxConfigCheckSeconds     = 86400;  // 24 h

// -----------------------------------------------------------------------------
//  End-to-end encryption.
//  The GNSS payload is encrypted (RSA-OAEP-SHA256 + AES-256-GCM) for the holder
//  of the receiver PRIVATE key, so the broker only ever sees ciphertext. This
//  device only needs the receiver PUBLIC key.
//
//  Generate the key pair with desktop/create_certificates.py, then paste the
//  contents of desktop/certs/receiver_public.pem below (in your Config.h). The
//  public key is not a secret, but keep this template's copy as a placeholder.
// -----------------------------------------------------------------------------
constexpr char kReceiverPublicKeyPem[] =
    "-----BEGIN PUBLIC KEY-----\n"
    "PASTE receiver_public.pem HERE (one C string line per PEM line, each\n"
    "ending with \\n). See desktop/certs/receiver_public.pem.\n"
    "-----END PUBLIC KEY-----\n";

// -----------------------------------------------------------------------------
//  microSD store-and-forward queue.
//
//  When the broker cannot be reached, each fix is sealed into the very same
//  encrypted envelope that would have been transmitted and appended to a queue
//  file on the microSD card (one envelope per line). On reconnect the whole
//  queue is drained in a single MQTT burst (a JSON array of envelopes) and the
//  file is cleared only after the broker's QoS-2 ack. Because only ciphertext
//  ever touches the card, a stolen card leaks nothing.
//
//  Set kSdEnabled to `false` to skip the card entirely; the SD/queue code is
//  then compiled out and undelivered fixes are simply dropped.
// -----------------------------------------------------------------------------
constexpr bool kSdEnabled = true;

// SPI pins for the microSD slot. These are the factory wiring of the
// T-SIM7000G board (shared HSPI bus dedicated to the card).
constexpr spi_host_device_t kSdSpiHost = SPI2_HOST;  // a.k.a. HSPI on the ESP32
constexpr int kSdPinMiso = 2;   // card DO  -> ESP32
constexpr int kSdPinMosi = 15;  // card DI  <- ESP32
constexpr int kSdPinSclk = 14;  // SPI clock
constexpr int kSdPinCs   = 13;  // chip select

// Where the FAT filesystem is mounted and the queue file lives inside it. The
// queue is line-delimited JSON (".jsonl"): one encrypted envelope per line.
constexpr char kSdMountPoint[]    = "/sdcard";
constexpr char kSdQueueFilePath[] = "/sdcard/queue.jsonl";

// Cached copy of the runtime settings last received from the broker. Unlike the
// queue this file is written in the CLEAR: it holds no position data, only the
// reporting interval and the sleep flag, so there is nothing worth encrypting.
constexpr char kSdSettingsFilePath[] = "/sdcard/settings.json";

// Safety cap on how many undelivered fixes the queue may hold. During a long
// outage the oldest entries are dropped once this many have accumulated, so the
// card can never fill up. Each envelope is ~1 KB, so the default is ~20 MB -
// tiny next to any real card, and about two weeks of backlog at the default
// reporting interval.
//
// This is a runtime setting (`queue_max_fixes`); the value here is only the
// DEFAULT. It is expressed as a count rather than a duration because a queued
// line is bare ciphertext with no timestamp to age it by - one fix goes in per
// reporting cycle, so the dashboard turns the count into "about N days at the
// current interval" for the human.
constexpr uint32_t kSdMaxQueuedFixes = 20000;

// How many queued envelopes go into a single burst message. A typical outage
// fits in one burst; a very long backlog is drained in several back-to-back
// bursts so the JSON array and the MQTT buffer never exceed the modest internal
// RAM (this board has no PSRAM, and the TLS stack is already memory-hungry).
//
// Size this by the arithmetic, not by taste. One envelope is ~1 KB - over half
// of it is the base64 RSA-3072-wrapped AES key, which every envelope carries
// separately - so a burst of N costs roughly N KB. That N KB is then held THREE
// times over at the moment of publish:
//
//   1. the batch vector read off the card (kept alive so rejected fixes can be
//      parked for retry after the API's verdict),
//   2. the joined JSON array, which must be ONE contiguous allocation, and
//   3. esp-mqtt's outbox copy - also contiguous - because we publish at QoS 2
//      and the client must be able to re-send until PUBCOMP.
//
// On top of that sit the mbedTLS session buffers (~20 KB) and the WebSocket
// buffer, all in the same internal DRAM. At 40 that came to ~117 KB of burst
// plus TLS, and the outbox's contiguous ~39 KB request began failing outright
// ("outbox_enqueue: Memory exhausted") once the heap was fragmented. 10 keeps
// the peak near 30 KB with comfortable margin.
//
// Lowering this costs no throughput worth measuring: the drain loop already
// fires bursts back-to-back within kBacklogFlushBudgetMs, and each burst is
// dominated by the broker and API ack waits, not by its size.
constexpr uint32_t kSdMaxBurstFixes = 10;

// How long to wait before re-attempting a backlog flush that achieved NOTHING.
// The backlog is flushed whenever the link is up - including on cycles with no
// position fix - and the attempt is offered on every GNSS poll (~kFixPollStepMs)
// while waiting for one. Without this pause a broker that accepts publishes but
// never acks would burn the whole acquire window in back-to-back
// kMqttPublishAckTimeoutMs timeouts. Note it applies only to an attempt that
// moved no data at all: a flush that shipped anything (or merely ran out of the
// budget below) is repeated on the very next poll, which is what lets a long
// backlog drain in back-to-back bursts. An MQTT reconnect clears the wait
// immediately, so a genuine link-up always drains at once.
constexpr uint32_t kBacklogFlushRetryMs = 600000;  // 10 minutes

// How long a single backlog flush may keep draining before it hands the CPU
// back. A flush keeps shipping bursts until the queue is empty, and the deepest
// backlog kSdMaxQueuedFixes allows is 500 bursts - minutes of work - which would
// otherwise all happen inside one GNSS poll callback, stalling the poll loop and
// the remote-settings poll beside it. With this budget the drain is spread over
// consecutive polls instead, losing nothing: whatever is already confirmed has
// left the card, and the next poll resumes where this one stopped.
constexpr uint32_t kBacklogFlushBudgetMs = 30000;  // 30 seconds

// Fixes the API explicitly REJECTED (bad timestamp, out-of-range value, unknown
// device, ...). They are kept apart from the live queue so a permanently
// unacceptable fix cannot sit at its head blocking fresh ones, and are re-offered
// on the slow schedule below.
//
// Retrying is worth it because several reject reasons are server-side and clear
// on their own: an unknown or deactivated device starts working the moment its
// row is provisioned, and a decrypt failure clears when the key is fixed.
constexpr char kSdRetryFilePath[] = "/sdcard/retry.jsonl";

// How long to wait between attempts on a rejected fix. Once a day: the reasons
// that do clear are fixed by a human on the server, so retrying sooner would just
// burn power and airtime to be told the same thing. Runtime setting
// (`retry_interval_h`); this is only the DEFAULT.
constexpr uint32_t kRetryIntervalHours = 24;

// Give up on a rejected fix that is still being refused after this long. This is
// the only path that deliberately discards data, so it is logged at error level.
// Zero disables the cap (retry forever - the file cap below still applies).
// Runtime setting (`retry_max_age_h`); this is only the DEFAULT.
constexpr uint32_t kRetryMaxAgeHours = 168;  // 7 days

// Safety cap on the retry file. Much smaller than the live queue: a healthy
// system rejects nothing, so a large number here would only mask a real problem.
constexpr uint32_t kSdMaxRetryEntries = 2000;

// -----------------------------------------------------------------------------
//  Boot log.
//
//  One plaintext line per boot on the card, plus the recent history printed to
//  the serial console at start-up. It records what nothing else does: the
//  esp_reset_reason() (POWERON / BROWNOUT / PANIC / TASK_WDT / DEEPSLEEP), a
//  boot counter, and whether the RTC domain kept its contents - which is what
//  separates "it crashed and rebooted" from "it lost power", because RTC memory
//  survives a reset but not a dropped rail.
//
//  Written in the CLEAR like the settings cache: it holds no position data, only
//  restart forensics. Set kBootLogEnabled to `false` and the whole thing is
//  compiled out.
// -----------------------------------------------------------------------------
constexpr bool kBootLogEnabled = true;

constexpr char kSdBootLogPath[] = "/sdcard/boot.log";

// Safety cap on the log. At ~70 bytes a line the default is about 14 KB, and
// 200 boots is far more history than any diagnosis needs - a device that reboots
// enough to wrap this has already told you what you needed to know.
constexpr uint32_t kSdMaxBootLogLines = 200;

// How many PREVIOUS boots to print at start-up, above the current one. Ten fits
// a terminal window and is enough to see a reboot loop for what it is.
constexpr uint32_t kBootLogPrintLines = 10;

// -----------------------------------------------------------------------------
//  Status LEDs.
//
//  Two indicators on the outside of the case, so the unit says what it is doing
//  without a serial cable:
//
//      YELLOW (kGnssLedPin)  blinking : hunting a GNSS fix
//                            solid    : locked
//                            dark     : not searching - asleep, or gave up
//
//      GREEN  (kWifiLedPin)  blinking : associating, or retrying in background
//                            solid    : connected, holding an IP
//                            dark     : radio stopped
//
//  Wire each pin to the LED's anode through a series resistor, cathode to
//  ground - or use a pre-wired 3 V LED with the resistor already in the lead,
//  which is what the build this was written for uses. ACTIVE HIGH matters: in
//  deep sleep the digital pads go high-impedance, and a high-Z source cannot
//  light an LED, so the indicators go genuinely dark with no hold logic, no RTC
//  pad and nothing to undo on the next boot.
//
//  18 and 19 are plain GPIOs with no strapping role and no RTC capability worth
//  spending elsewhere. Set a pin to -1 to drop that indicator; set
//  kStatusLedsEnabled to false and the task is never created at all.
// -----------------------------------------------------------------------------
constexpr bool     kStatusLedsEnabled   = true;
constexpr int      kGnssLedPin          = 18;   // yellow
constexpr int      kWifiLedPin          = 19;   // green
constexpr bool     kStatusLedActiveHigh = true;
constexpr uint32_t kStatusLedTickMs     = 100;  // how often the pins refresh
constexpr uint32_t kStatusLedBlinkMs    = 500;  // half a blink period

// -----------------------------------------------------------------------------
//  Power switch.
//
//  A plain mechanical switch between kPowerSwitchPin and GROUND. Closed means
//  run; open means sleep until it is closed again. The pin's INTERNAL pull-up
//  supplies the open state, so no external resistor is needed - which is exactly
//  why the pin has to be one that HAS an internal pull-up. GPIOs 34-39 have none
//  in silicon and would need a board resistor.
//
//  It must also be RTC-capable, because ext0 is the only thing that can wake the
//  chip on a LEVEL. That pair of requirements is what makes 33 the pin: 0 and 12
//  are strapping pins that would break booting, 2/13/14/15 are the card, 4/26/27
//  the modem, 21/22 the I2C bus, 35/36 the sense inputs, 25 the modem's DTR, and
//  16/17 are the WROVER's PSRAM. See kAdxlInt2Pin for what had to move.
//
//  WHAT "OFF" ACTUALLY COSTS. The T-SIM7000G has no rail the ESP32 can cut, so
//  the board's LDO and charger IC stay powered no matter what: expect ~1-2 mA,
//  not microamps. What the firmware does cut is everything it can reach - the
//  modem via AT+CPOWD (which takes the GNSS engine and the antenna amplifier
//  with it), the card, the radio, the indicators - and then deep-sleeps with
//  ext0 as the ONLY wake source. The pack's protection board and the charger are
//  deliberately untouched: charging still works with the switch off.
//
//  Set kPowerSwitchEnabled to false to disable the feature; the device then
//  always runs, exactly as it did before.
// -----------------------------------------------------------------------------
constexpr bool     kPowerSwitchEnabled    = true;
constexpr int      kPowerSwitchPin        = 33;  // internal pull-up; INT2 moved to 34
constexpr int      kPowerSwitchRunLevel   = 0;   // closed to GND = run
constexpr uint32_t kPowerSwitchDebounceMs = 100;
// How often the switch is re-read while the device is awake and waiting out its
// reporting interval. One extra task wake-up a second, against a radio drawing
// tens of milliamps, is what buys "the switch takes effect within a second".
constexpr uint32_t kPowerSwitchPollMs = 1000;

// -----------------------------------------------------------------------------
//  Deep sleep (only used when the "sleep_between" setting is on).
//
//  Between reports the modem is powered right down - which also cuts the GNSS
//  engine, the active antenna's amplifier and the LTE PA - the SD card is
//  unmounted, and the ESP32 enters deep sleep. Deep sleep does not resume: the
//  chip REBOOTS on wake and app_main() runs from the top, re-mounting the card
//  and reconnecting WiFi/MQTT. Budget for that: every cycle pays a fresh TLS
//  handshake and a cold GNSS acquisition, so an interval of a few minutes or
//  more is where this actually starts saving energy.
//
//  The RTC timer is always armed, for (interval_s - time spent since the fix was
//  captured), so reports stay on a steady cadence rather than drifting by however
//  long the publish took.
// -----------------------------------------------------------------------------

// Optional second wake source: an external signal on an RTC-capable GPIO (ext0),
// e.g. an ignition-sense or motion line that should report a position early.
//
//   kWakeGpioPin = -1  ->  disabled; the timer is the only wake source.
//   kWakeGpioPin >= 0  ->  ext0 wake is armed on that pin, and the matching
//                          internal pull (down for level 1, up for level 0) is
//                          held through sleep.
//
// This is now the POWER SWITCH's pin and is derived from it below - ext0 is one
// piece of hardware and cannot serve two signals. The motion wake from the
// accelerometer therefore uses ext1 on kAdxlInt1Pin (32) - see kMotionWakePin
// below - which is RTC-capable and idles LOW, so ESP_EXT1_WAKEUP_ANY_HIGH is the
// mode; ext0 and ext1 can be armed together.
//
// ext0 is armed ONLY for the switched-off sleep, never for a timed one. A timed
// sleep happens with the switch ON, i.e. with the pin already sitting at the run
// level - and ext0 is level-triggered, so arming it there would wake the chip
// the instant it went down.
//
// For the record, the full picture on this board: 2, 13, 14, 15 are the card,
// 4, 26, 27 the modem, 21/22 the I2C bus, 35/36 the sense inputs, 25 the modem's
// DTR, 12 the onboard LED, 16/17 the WROVER's PSRAM and 6-11 the flash. 18/19
// are the status LEDs, 32/34 the ADXL interrupts, 33 the switch. That leaves 23
// and 39. Note that 34-39 are input-only with no internal pull resistors, so
// anything there needs an external one.
constexpr int kWakeGpioPin   = kPowerSwitchEnabled ? kPowerSwitchPin : -1;
constexpr int kWakeGpioLevel = kPowerSwitchEnabled ? kPowerSwitchRunLevel : 1;

// ext0 is ONE piece of hardware and the power switch owns it. Deriving the wake
// pin from the switch above rather than repeating it is what stops the two
// drifting apart into a device that goes to sleep and never wakes up.
static_assert(!kPowerSwitchEnabled || kWakeGpioPin == kPowerSwitchPin,
              "the ext0 wake pin must be the power switch pin");
static_assert(!kPowerSwitchEnabled || kWakeGpioLevel == kPowerSwitchRunLevel,
              "the ext0 wake level must be the power switch's run level");

// And it must not be a pin the accelerometer is driving: the ADXL's INT outputs
// are push-pull, so a switch sharing one would read the sensor, not the switch.
static_assert(!kPowerSwitchEnabled || kPowerSwitchPin != kAdxlInt1Pin,
              "the power switch cannot share the ADXL345 INT1 pin");
static_assert(!kPowerSwitchEnabled || kPowerSwitchPin != kAdxlInt2Pin,
              "the power switch cannot share the ADXL345 INT2 pin");

// Floor on the deep-sleep duration. If publishing a fix overran the interval
// there is no time left to sleep, but bouncing straight back through a reboot
// would be worse than pausing briefly first.
constexpr uint32_t kMinDeepSleepMs = 1000;

// -----------------------------------------------------------------------------
//  Motion wake (accelerometer wake + separate moving / standby settings).
//
//  With motion wake on, the device runs one of TWO sets of the three per-mode
//  settings: STANDBY (the top-level interval_s, sleep_between and fix_timeout_s)
//  while the car is parked, and MOVING (the document's "motion.moving" object)
//  while it is driving. The queue, retry and config re-check settings are shared
//  by both. MotionTracker owns the switch:
//
//      STANDBY   runs the standby set. Asleep (standby sleep_between), it has
//                TWO wake sources: the RTC timer at the standby interval, and the
//                ADXL345 activity interrupt on INT1 (ext1 on kMotionWakePin).
//                Awake, it polls the same interrupt every kMotionActivityPollMs.
//                A timer wake stays in STANDBY: one plain report, then back to
//                sleep - unless that fix is faster than speed_kmph, which goes
//                straight to MOVING.
//      CHECKING  entered on an accelerometer wake, a power-on or a power-switch
//                wake (not a timer wake). Stays awake for up to wake_wait_s,
//                acquiring GNSS every kMotionCheckPollMs and publishing only the
//                FIRST fix. A fix faster than speed_kmph moves on to MOVING;
//                otherwise the device goes back to STANDBY.
//      MOVING    runs the moving set and publishes every fix. Each fix faster than
//                speed_kmph pushes the deadline out to now + stop_wait_s; once it
//                passes, back to STANDBY.
//
//  All of these are runtime settings (the "motion" object of the config document,
//  cached on the card like every other setting, and carried by every schedule
//  profile). The values here are only the defaults for a device that has never
//  been told otherwise, taken from docs/MOTION-WAKE-THRESHOLDS.md. The feature is
//  ON by default: a tracker that reports every 30 s while driving and every
//  20 min while parked is what this device is for. It can be switched off from
//  the dashboard, which leaves the standby set as the only one.
//
//  Requires kAdxlEnabled. Without a working accelerometer the timer still wakes
//  the device, so motion mode degrades to "look for movement every interval".
// -----------------------------------------------------------------------------
constexpr bool kDefaultMotionWakeEnabled = true;

// Wake threshold, in milli-g. The ADXL345 compares in steps of 62.5 mg
// (THRESH_ACT), so the value is rounded to the nearest step: 63 mg is step 1, the
// most sensitive setting the data supports. The floor is that one step -
// THRESH_ACT = 0 is the value the datasheet warns misbehaves - and the ceiling is
// the sensor's +/-2 g range, beyond which a reading cannot change by much more.
//
// The default is step 3 (187.5 mg), the step nearest 0.16 g - written as 188 so
// the stored number is what the sensor actually uses rather than a value it
// silently rounds. Less eager than step 1: a door slam or a passing lorry wakes
// the device less often, and a real pull-away still clears it.
constexpr uint32_t kDefaultMotionThresholdMg = 188;
constexpr uint32_t kMinMotionThresholdMg     = 63;
constexpr uint32_t kMaxMotionThresholdMg     = 2000;

// A fix counts as MOVING when its GNSS speed is strictly above this. Not zero: a
// parked receiver reports 0-3 km/h of jitter, which would keep the device awake.
constexpr uint32_t kDefaultMotionSpeedKmph = 3;
constexpr uint32_t kMinMotionSpeedKmph     = 1;
constexpr uint32_t kMaxMotionSpeedKmph     = 50;

// How long a wake may look for a moving fix before going back to sleep. Ten
// minutes covers a cold GNSS start, and a driver who gets in and pulls away
// several minutes later.
constexpr uint32_t kDefaultMotionWakeWaitSeconds = 600;
constexpr uint32_t kMinMotionWakeWaitSeconds     = 30;
constexpr uint32_t kMaxMotionWakeWaitSeconds     = 3600;

// How long after the LAST moving fix the device stays in moving mode. Fifteen
// minutes rides out traffic stops and a quick errand without ending the trip;
// shorter costs a fresh wake at more stops, longer only burns awake time.
constexpr uint32_t kDefaultMotionStopWaitSeconds = 900;
constexpr uint32_t kMinMotionStopWaitSeconds     = 60;
constexpr uint32_t kMaxMotionStopWaitSeconds     = 7200;

// The MOVING set's defaults. Its accepted ranges are the standby ones above
// (kMin/kMaxSendIntervalSeconds and friends) - a setting means the same thing in
// either mode. Only these three differ per mode: the queue cap, both retry knobs
// and the config re-check are shared, so a mode switch can never be what trims
// the queue or abandons a rejected fix.
constexpr uint32_t kDefaultMovingSendIntervalSeconds = 30;
constexpr bool     kDefaultMovingSleepBetweenSends   = false;
constexpr uint32_t kDefaultMovingFixTimeoutSeconds   = 180;

// Gap between GNSS acquires while CHECKING. Short on purpose: the receiver is
// already running, and the whole point of the window is to catch the car pulling
// away. Fixes taken here are not published (only the first one is), so this
// costs no airtime.
constexpr uint32_t kMotionCheckPollMs = 5000;

// How often an AWAKE standby device reads the accelerometer's activity latch. One
// I2C read a second; the wait loop already wakes this often for the power switch.
constexpr uint32_t kMotionActivityPollMs = 1000;

// Drop the ADXL345 to its 25 Hz low-power rate while the ESP32 sleeps: about
// 40 uA instead of 140 uA, and 25 Hz still sees a car start. Restored on wake.
constexpr bool kMotionWakeLowPowerSensor = true;

// The ext1 wake pin: the ADXL345's INT1 line. Push-pull and active HIGH
// (DATA_FORMAT INT_INVERT clear), so ext1 wakes on ANY_HIGH, and an RTC pulldown
// keeps the pin quiet should the sensor ever be absent. ext0 belongs to the
// power switch - see kWakeGpioPin above.
constexpr int kMotionWakePin = kAdxlInt1Pin;
static_assert(!kPowerSwitchEnabled || kMotionWakePin != kPowerSwitchPin,
              "the motion wake pin cannot be the power switch pin");

// -----------------------------------------------------------------------------
//  Known Bluetooth devices (who is in the car).
//
//  The device remembers up to 15 phones, watches and tags. When the accelerometer
//  starts a check it looks for them, and again every interval for as long as the
//  car moves, and records each search in the event history: who was found, or that
//  nobody was. Needs motion wake - without it nothing says the car is moving.
//
//  Devices are added and removed only from the dashboard, with commands on the
//  topic below. A command is acted on only when it carries the server's signature,
//  which is checked against kCommandPublicKeyPem - so nobody who controls the
//  broker can teach this device a phone of their own. The pairing keys stay in this
//  chip's flash (NVS) and never leave it.
//
//  Both the broker ACL (READ on kCommandTopic) and the key are per device. The
//  Config.h downloaded from the dashboard has them filled in; without a key the
//  feature switches itself off and everything else runs as before.
// -----------------------------------------------------------------------------
constexpr bool kBluetoothEnabled = true;

constexpr char kCommandTopic[] = "devices/GNSSXX/cmd";

// The server's ECDSA P-256 PUBLIC key for this device's commands. Public, so it is
// not a secret - but a wrong one means no command is ever obeyed.
constexpr char kCommandPublicKeyPem[] =
    "-----BEGIN PUBLIC KEY-----\n"
    "Your server's command key here\n"
    "-----END PUBLIC KEY-----\n";

// The name a phone lists this device under in its own Bluetooth settings after
// pairing. The device never advertises itself, so nobody else can see it.
constexpr char kBluetoothName[] = "Car tracker";

// Search defaults, for a device the dashboard has never told otherwise ("motion.
// bluetooth" in the config document). The interval runs from the start of one
// search to the start of the next, whether or not anybody was found; the search
// time is how long one search looks before it reports "nobody". The first pass over
// every known device is always finished, even when that takes a little longer.
constexpr bool     kDefaultBluetoothSearchEnabled   = true;
constexpr uint32_t kDefaultBluetoothIntervalSeconds = 600;
constexpr uint32_t kMinBluetoothIntervalSeconds     = 60;
constexpr uint32_t kMaxBluetoothIntervalSeconds     = 86400;  // 24 h
constexpr uint32_t kDefaultBluetoothSearchSeconds   = 60;
constexpr uint32_t kMinBluetoothSearchSeconds       = 10;
constexpr uint32_t kMaxBluetoothSearchSeconds       = 300;

// How long a pairing waits for the next step before giving up, and how long the
// device then stays awake so that a second attempt does not have to wait for its
// next wake-up. The first matches the API, which ends the session after 5 minutes.
constexpr uint32_t kBluetoothPairingTimeoutMs = 300000;  // 5 minutes
constexpr uint32_t kBluetoothPairingLingerMs  = 120000;  // 2 minutes

// How often the awake device looks for a command while waiting out an interval -
// the wait loop already wakes this often for the power switch.
constexpr uint32_t kBluetoothPollMs = 1000;

}  // namespace config

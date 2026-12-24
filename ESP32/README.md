# Car Position Tracking — GNSS subsystem (ESP32 + SIM7000G)

> ### ⚠️ Non-commercial test project
>
> Part of **[carPosTracking](../README.md)** — a personal project built for learning and
> experimentation. **Not a product, not a service**: no warranty, no support, no uptime
> expectation. Licensed under the [PolyForm Noncommercial License 1.0.0](../LICENSE) —
> **commercial use is not permitted**.
>
> The system handles precise vehicle location data, which is personal data under the GDPR.
> See the [privacy policy](../docs/PRIVACY.md).

Firmware for the **LilyGO TTGO T-SIM7000G** (ESP32-WROVER-B + SIMCom SIM7000G)
that reads the GNSS position from the modem's *integrated* GNSS receiver using
**all available constellations** (GPS, GLONASS, BeiDou, Galileo), returns
**position, speed and time**, and **publishes each fix — end-to-end encrypted —
to an MQTT broker** over a secure WebSocket (`wss://`).

The [backend's MQTT ingest pipeline](../API/CarPosAPI/README.md) subscribes to the
broker and decrypts the stream; the broker itself only ever sees ciphertext.

It is written in **C++** on top of **ESP-IDF** (built with **PlatformIO**) and
is split into small, single-purpose classes so it is easy to read, extend and
reuse.

---

## Features

- 📍 Read latitude, longitude, altitude, **speed** and **UTC time**.
- 🛰️ Uses GPS + GLONASS + BeiDou + Galileo together for a faster, better fix.
- 🎯 **Averaged positions**: every report is built from **four** readings — the
  noisy first fix after a lock is discarded and the next three are averaged — so
  a parked car stops wandering. See
  [Averaged position reports](#averaged-position-reports).
- 🧭 **ADXL345 accelerometer** (GY-291) over I2C: the raw X/Y/Z acceleration
  (in g) rides along with every position report — optionally as the **strongest
  per-axis reading of the whole interval** rather than one instantaneous sample,
  so braking and potholes between two reports are not missed.
- 🔋 **Battery monitor**: pack state of charge measured on the sense pin
  (GPIO35) and mapped through a **Li-ion discharge curve** (not a straight line),
  plus charge detection on that same pin — a value of `0` is the agreed
  "charging" sentinel.
- 📊 **Battery measurement**: the pack voltage is sampled **every 0.5 s for the
  whole time the device is awake** — boot, modem, MQTT connect and the entire fix
  hunt — then **trimmed of outliers** and taken down to its **median**, so a
  transmit droop is a minority of the samples rather than all of them, and scored
  with the Li-ion curve. See [Battery measurement](#battery-measurement).
- 🔌 **Charger-disconnect report**: while the charger is connected the pack is
  invisible to the ADC, so the first true reading of a trip only exists once it
  comes off. On that edge — and only when the cycle found no position — the
  firmware spends one more acquire chasing one, so the news does not wait for the
  next lock. See [Charger-disconnect report](#charger-disconnect-report).
- 🔋 **Power the whole modem off** between reads to minimise battery drain
  (plus a lighter "GNSS engine only" off switch).
- 📶 **Optional WiFi** (station mode): connect to a network with one flag, or
  disable it entirely. Credentials are kept out of Git.
- 📡 **Optional MQTT publishing**: each fix is pushed to a broker over secure
  WebSocket (`wss://`), with automatic background (re)connection.
- 🔒 **End-to-end encryption** of every payload (RSA-OAEP-SHA256 + AES-256-GCM):
  only the holder of the receiver's private key can read a position — the broker
  cannot.
- 💾 **microSD store-and-forward**: a fix the broker doesn't acknowledge is
  saved — *already encrypted* — to a queue file on the SD card and re-sent in an
  encrypted **burst** once the link returns. Nothing is lost during an outage,
  and only ciphertext ever touches the card. The backlog goes out **as soon as
  the link is back, with or without a current position lock** — a car parked in
  a garage still empties its card.
- ⚙️ **Remote settings over MQTT**: the reporting interval, the
  power-down-between-reports flag, the GNSS lock timeout, the undelivered-fix cap,
  the retry policy and the settings re-check interval — plus the
  [motion-wake](#motion-wake) block — are all pushed from the
  broker on a retained config topic, validated, clamped, and cached on the SD card
  so they survive a reboot with no network. An **awake device applies a change
  within a second** — it blocks on an event group that the arriving message itself
  signals, so the responsiveness costs no extra power. Each document carries a
  revision number the device echoes back in every report, so the dashboard can
  tell a published change from an applied one.
- 😴 **Deep sleep between reports**: when told to, the firmware powers the modem
  right down (GNSS engine, antenna amplifier and LTE PA all go with it) and puts
  the ESP32 into deep sleep for the rest of the interval.
- 📣 **Status messages & Last Will**: before every sleep or shutdown the device
  says *why* — going to sleep on its interval (and for how long), going to sleep
  because the car is parked, switched off, battery low, or an error — and an MQTT
  **Last Will** makes the broker say "connection lost" for it when it drops
  without a goodbye. It also reports every wake (timer, accelerometer, power
  switch) and every motion-wake step (checking, moving, parked, stopped). After a
  reboot it reports the reset reason, so a crash or a brown-out reaches the
  dashboard. Sealed like every fix; said out of range, they wait on the SD card.
  See [Status messages & Last Will](#status-messages--last-will).
- 🪫 **Low-battery cut-off**: below a threshold the device reports "battery low",
  shuts everything down and sleeps, waking only to re-check the pack, and starts
  again once it is charged. See [Low-battery cut-off](#low-battery-cut-off).
- 🚗 **Motion wake**: the ADXL345's activity interrupt wakes the sleeping ESP32
  when the car starts to move, and the device then reports on a **second, faster
  set of reporting settings** (interval, sleep, fix timeout) until the car has
  stood still for a while. AC-coupled on all three axes, so it works however the
  sensor is mounted. On by default; switched off, the device behaves exactly as
  it did before. See [Motion wake](#motion-wake).
- 📱 **Known Bluetooth devices**: remembers up to 15 phones, watches and tags, looks
  for them when the car is touched and regularly while it drives, and reports every
  search. A device counts only once it has proved it holds its pairing key. Added and
  removed from the dashboard, by signed command only. See
  [Known Bluetooth devices](#known-bluetooth-devices).
- 🧾 **Boot log**: one line per boot on the SD card — reset reason, boot counter,
  free heap — and the recent history printed to serial at start-up, so an
  unexplained restart can be diagnosed after the fact. Because RTC memory
  survives a reset but not a lost rail, it separates **"it crashed"** from
  **"it lost power"**, which the serial console alone never could.
- 💡 **Two status LEDs**: yellow for the GNSS hunt, green for WiFi — blinking
  while working, solid when done, dark when the subsystem is off. See
  [Status LEDs](#status-leds).
- 🔘 **Hardware power switch**: a plain switch to ground puts the whole unit into
  the deepest sleep the board allows and holds it there until it is switched back
  on. Charging and the pack's protection board are untouched. See
  [Power switch](#power-switch).
- 🐛 **GNSS debug mode** (one flag in the config file): prints every value read
  from the module *and* how many satellites of each constellation are in view.
- 🧱 Clean class-per-file structure, heavily commented.

---

## Project layout

```
src/
├── main.cpp                 ← Example app: wires the classes together & loops
│
├── config/
│   ├── Config.example.h     ← Committed template (NO secrets) — copy to Config.h
│   └── Config.h             ← ★ EDIT ME (git-ignored): pins, WiFi creds, flags
│
├── serial/
│   ├── SerialPort.h/.cpp    ← Thin wrapper over the ESP-IDF UART driver
│
├── modem/
│   ├── Sim7000Modem.h/.cpp  ← Modem power (PWRKEY) + AT command transport
│
├── wifi/
│   ├── WifiManager.h/.cpp   ← Optional WiFi station: begin / connect / status
│
├── gnss/
│   ├── GnssData.h           ← Plain data structs (GnssFix, GnssSatelliteCounts…)
│   ├── CgnsinfParser.h/.cpp ← Decodes the AT+CGNSINF position reply
│   ├── NmeaParser.h/.cpp    ← Counts satellites per constellation (NMEA GSV)
│   ├── GnssModule.h/.cpp    ← ★ The high-level API you call from your code
│   └── FixAverager.h/.cpp   ← Drop the first fix, publish the mean of the next 3
│
├── crypto/
│   ├── PayloadCrypto.h/.cpp ← Hybrid RSA-OAEP + AES-256-GCM payload encryption
│   └── AckCrypto.h/.cpp     ← The mirror image: opens the API's encrypted acks
│
├── sensors/
│   ├── AccelData.h             ← Plain AccelSample struct (X/Y/Z in g)
│   ├── Adxl345.h/.cpp          ← I2C driver for the ADXL345 accelerometer
│   └── AccelPeakTracker.h/.cpp ← Per-axis peak of the interval, on its own task
│
├── motion/
│   ├── MotionTracker.h/.cpp    ← Motion wake: STANDBY / CHECKING / MOVING, and which settings apply
│   └── MotionChange.h          ← One reported transition: checking / moving / no motion / stopped …
│
├── bluetooth/
│   ├── BluetoothManager.h/.cpp  ← ★ What main() sees: decides what the radio does next
│   ├── SearchScheduler.h/.cpp   ← When to look: on a touch, then every interval
│   ├── SearchTrigger.h          ← Why a search started: accelerometer / interval
│   ├── PresenceSearch.h/.cpp    ← One look around: which known devices are here
│   ├── PairingAgent.h/.cpp      ← One pairing session, from scan to stored key
│   ├── PairingReport.h          ← Where that session stands, as sent to the dashboard
│   ├── CandidateList.h/.cpp     ← What the person can choose from
│   ├── PairingCandidate.h       ← One entry of that list
│   ├── KnownDeviceStore.h/.cpp  ← The known devices, in NVS
│   ├── KnownDevice.h            ← One of them
│   ├── BondVault.h/.cpp         ← A copy of the pairing keys Bluedroid cannot erase
│   ├── BleBond.h/.cpp           ← One stored BLE pairing; resolves changing addresses
│   ├── CommandInbox.h/.cpp      ← Commands on their way from the MQTT task
│   ├── CommandVerifier.h/.cpp   ← Signature, addressee, nonce, sequence number
│   ├── BluetoothCommand.h       ← A command that has passed
│   ├── BluetoothReporter.h/.cpp ← Search / pairing / removal → status messages
│   ├── BluetoothWorker.h/.cpp   ← Runs one radio job at a time on its own task
│   ├── BluetoothStack.h/.cpp    ← The radio (controller + Bluedroid), up only when needed
│   ├── AdvertParser.h/.cpp      ← Name and kind out of a broadcast
│   └── BluetoothEvent.h, BluetoothAddress.h, BluetoothTransport.h, BleAddressKind.h, DeviceCategory.h
│
├── events/
│   ├── WakeCause.h              ← What woke the device: timer / accelerometer / power switch
│   ├── ActivityReporter.h/.cpp  ← When to record a wake or a motion step
│   └── EventLog.h/.cpp          ← Status events: publish now, or keep on the card and drain later
│
├── status/
│   ├── StatusLed.h/.cpp        ← One LED: a mode (off/blink/on) → a pin level
│   └── StatusLeds.h/.cpp       ← The two indicators + the blink task
│
├── mqtt/
│   ├── MqttClient.h/.cpp        ← Broker transport (esp-mqtt over wss/TLS)
│   ├── TelemetrySample.h        ← Aggregate: position + battery + accel
│   ├── TelemetryPublisher.h/.cpp← Sample → JSON → encrypt (seal/publish)
│   ├── AckWatcher.h/.cpp       ← Did the API actually store it? (per-envelope)
│   ├── CommandGreeting.h        ← What "online" adds on a device that takes commands
│   ├── OfflineReason.h          ← Why the device is leaving: sleep / parked / off / battery / error
│   ├── StatusPublisher.h/.cpp   ← Seal every status message, publish "online", seal the Last Will
│   └── PresenceReporter.h/.cpp  ← When to say "online" (per connection) and "goodbye"
│
├── sdcard/
│   ├── SdCard.h/.cpp        ← Mount/format the card + line-oriented file IO
│   ├── FixQueue.h/.cpp      ← Persistent FIFO of encrypted envelopes on the card
│   ├── RetryQueue.h/.cpp    ← Rejected fixes, re-offered on a slow schedule
│   └── FixForwarder.h/.cpp  ← Publish-now-or-store; flush the backlog, lock or not
│
├── settings/
│   ├── DeviceSettings.h/.cpp   ← The settings in force: version + standby set + shared knobs + motion block
│   ├── ModeSettings.h/.cpp     ← The three per-mode reporting knobs of ONE mode, validated & clamped
│   ├── MotionSettings.h/.cpp   ← The motion block: wake threshold, timings, the moving set
│   ├── BluetoothSettings.h/.cpp ← The bluetooth block inside it: on/off, interval, search time
│   ├── SettingsCodec.h/.cpp    ← DeviceSettings ⇄ the config JSON (one format)
│   ├── SettingsStore.h/.cpp    ← Cache them, in the clear, on the SD card
│   ├── SettingsApplier.h/.cpp  ← Push the storage settings into the two queues, never losing data
│   ├── RemoteSettings.h/.cpp   ← Subscribe to the config topic; apply & persist
│   ├── UpdateSignal.h/.cpp     ← One wake-up shared by both retained-topic watchers
│   ├── ScheduleBundle.h/.cpp   ← The profiles + weekly windows this device switches on
│   ├── ScheduleCodec.h/.cpp    ← ScheduleBundle ⇄ the bundle JSON (one format)
│   ├── ScheduleStore.h/.cpp    ← Cache the bundle, in the clear, on the SD card
│   ├── ScheduleEvaluator.h/.cpp← Which profile is in force, and when that changes
│   ├── RemoteSchedule.h/.cpp   ← Subscribe to the schedule topic; apply & persist
│   └── SettingsSelector.h/.cpp ← Config vs. schedule vs. override: the precedence rule
│
├── util/
│   ├── ScopedLock.h/.cpp     ← RAII guard for a FreeRTOS mutex
│   ├── CivilTime.h/.cpp      ← Civil dates ⇄ epoch ⇄ ISO-8601, no libc timezone
│   └── DeviceClock.h/.cpp    ← UTC wall clock seeded from GNSS; survives deep sleep
│
└── power/
    ├── AdcSampler.h/.cpp          ← The one owner of ADC1: raw counts + calibrated mV
    ├── BatteryData.h              ← Plain BatteryStatus struct (percent + charging)
    ├── BatteryMonitor.h/.cpp      ← Charge-sense on GPIO35 + the AT+CBC fallback %
    ├── BatteryMethodsData.h       ← Plain struct: one pack measurement (mV + %)
    ├── BatteryWindowSampler.h/.cpp← Sample the pack every 0.5 s, all cycle, on its own task
    ├── BatteryMethods.h/.cpp      ← Measure the pack: trimmed window median + Li-ion curve
    ├── BatteryReporter.h/.cpp     ← Picks the ONE percent that goes on the wire
    ├── ChargerWatcher.h/.cpp      ← Spots the charger-off edge (RTC-backed)
    ├── BootJournal.h/.cpp         ← Why this device restarted: one line per boot
    ├── LowBatteryGuard.h/.cpp     ← Stop before the pack runs flat; resume when charged
    ├── PowerSwitch.h/.cpp         ← The run/sleep switch, debounced
    └── DeepSleepController.h/.cpp ← Ordered shutdown + wake sources + deep sleep
```

### How the layers fit together

```
        ┌─────────────────────────────┐
        │          main.cpp           │   your application
        └───────┬─────────────────┬───┘
          uses  │                 │ uses
   ┌────────────▼────────┐        │
   │     FixAverager     │        │  average away the noisy
   │ acquire → mean of 3 │        │  first fix after a lock
   └────────────┬────────┘        │
          uses  │                 │
   ┌────────────▼────────┐  ┌─────▼──────────────┐
   │      GnssModule     │  │    FixForwarder    │  publish now, or store
   │ begin/readFix/power…│  │ process / flush    │  & flush without a lock
   └───────┬─────────┬───┘  └──┬──────┬───────┬──┘
    uses   │         │ uses    │ uses │ uses  │ uses
   ┌───────▼──────┐ ┌▼─────────▼──┐ ┌─▼──────────────┐ ┌──────────────┐
   │ Sim7000Modem │ │CgnsinfParser│ │TelemetryPublish│ │   FixQueue   │
   │ power + AT   │ │NmeaParser   │ │ er (seal fix)  │ │ SD FIFO      │
   └───────┬──────┘ └─────────────┘ └──┬──────────┬──┘ └──────┬───────┘
    uses   │                    uses   │          │ uses      │ uses
   ┌───────▼──────┐          ┌─────────▼──────┐ ┌─▼──────────┐ │
   │  SerialPort  │          │ PayloadCrypto  │ │ MqttClient │ │
   │  UART bytes  │          │ RSA-OAEP+GCM   │ │ esp-mqtt   │ │
   └──────────────┘          └────────────────┘ │ QoS-2 ack  │ │
                                                 └────────────┘ │
                                              ┌─────────────────▼┐
                                              │      SdCard       │  FAT on µSD
                                              │  mount + file IO  │
                                              └───────────────────┘
```

Each class has exactly one job, which makes the system easy to follow and to
test:

| Class | Responsibility |
|-------|----------------|
| `SerialPort` | Send/receive bytes over a UART; read a line. Nothing else. |
| `Sim7000Modem` | Turn the modem on/off (PWRKEY) and run AT commands. |
| `WifiManager` | Optional WiFi station: init the stack, connect, report status. |
| `CgnsinfParser` | Turn one `+CGNSINF:` line into a `GnssFix`. |
| `NmeaParser` | Count satellites per constellation from `GSV` sentences. |
| `GnssModule` | The friendly API: configure, read a fix, manage power, debug. |
| `FixAverager` | Discard the first fix after a lock; publish the mean of the next three readings. |
| `Adxl345` | I2C driver: configure the ADXL345 and return one X/Y/Z sample (g); arm, poll and clear its activity interrupt (the motion-wake line). |
| `AdcSampler` | The single owner of ADC1: claims pins, serves raw counts and calibrated millivolts. |
| `BatteryMonitor` | Charging detection (GPIO35, via `AdcSampler`) — the single source of that verdict — plus the fallback pack % (Li-ion curve over the modem's `AT+CBC`). |
| `BatteryWindowSampler` | Sample the pack every `kBatteryWindowSampleMs` on its own task and hold the raw counts until the report takes them. |
| `BatteryMethods` | Measure the pack: that window, outlier-trimmed and medianed, scored with the Li-ion curve. |
| `BatteryReporter` | Turn that measurement into the single `battery_pct` the payload carries — sentinel, floor, or absent. |
| `ChargerWatcher` | Remember the charger across cycles (and deep sleeps) and report the moment it comes off. |
| `BootJournal` | Record *why* the device restarted — reset reason, boot counter, whether RTC memory survived. |
| `PayloadCrypto` | Seal a plaintext string into the encrypted JSON envelope (and stamp its `id`). |
| `AckCrypto` | The inverse: open an ack sealed to this device's own private key. |
| `MqttClient` | Connect to the broker (esp-mqtt/TLS); publish, subscribe, confirm QoS-2 delivery. |
| `TelemetryPublisher` | Format a `TelemetrySample` as JSON and encrypt it (`sealSample`); publish one. |
| `AckWatcher` | Collect the API's per-envelope verdicts; answer "was this fix actually stored?". |
| `StatusPublisher` | Format a status message (online / offline / wake / motion) and seal it like a fix; publish "online"; seal the Last Will. |
| `PresenceReporter` | Decide *when*: "online" once per new connection (with the reset reason on the first), "offline because …" before every sleep. |
| `ActivityReporter` | Decide *when*: the wake that started this boot, and every step `MotionTracker` reports. |
| `EventLog` | Deliver offline / wake / motion events in order: publish now, or keep them on the card (`events.jsonl`) and drain them when the link is back. |
| `LowBatteryGuard` | Decide when the pack is too low to run and when it has recovered; remember the verdict across the sleep it causes. |
| `SdCard` | Mount/format the microSD (FAT) and read/append/trim/filter files — every helper streams, one line at a time. |
| `FixQueue` | Persistent FIFO of encrypted envelopes on the card (with a size cap). |
| `RetryQueue` | Fixes the API rejected, with a next-attempt time and a give-up age. |
| `FixForwarder` | Publish a fix (plus any backlog) or store it; flush the card as a burst whenever the link is up — no position lock needed. |
| `DeviceSettings` | Hold the *valid* settings in force — version, the standby set, the four knobs shared by both modes (queue cap, retry pacing and give-up age, config re-check) and the motion block; clamp anything out of range. |
| `ModeSettings` | One mode's three reporting values (interval, sleep, fix timeout), with their bounds. Used twice: standby and moving. |
| `MotionSettings` | The motion block: on/off, wake threshold (mg → sensor steps), speed, the two windows, and the moving set. |
| `MotionTracker` | The motion-wake state machine (STANDBY / CHECKING / MOVING): which set is in force, whether a fix is published, what survives a deep sleep; reports every transition. |
| `BluetoothManager` | Obey verified commands, start the most important radio job (pairing, clean-up, search) and pass its result to flash and to the server. |
| `SearchScheduler` | Decide when a search is due, also across the sleeps of a trip. |
| `PresenceSearch` | One search: which known devices are here and can prove it. |
| `PairingAgent` | One pairing session: scan, choice, code, stored key. |
| `CommandVerifier` | Accept a command only if the server signed it, for this device and this connection, and it is new. |
| `BluetoothStack` | Bring the radio up and down; turn Bluedroid's callbacks into one queue of events. |
| `SettingsCodec` | The one definition of the config JSON, for both the wire and the card. |
| `SettingsStore` | Cache the settings on the card; fall back to defaults when unreadable. |
| `RemoteSettings` | Subscribe to the config topic; validate, apply and persist what arrives. |
| `DeepSleepController` | Say why (status message), quiesce MQTT/WiFi/modem/card in order, arm the wake sources (timer, power switch, accelerometer), sleep. |

---

## Wiring

Everything below hangs off a **LilyGO TTGO T-SIM7000G** (ESP32-WROVER-B). The
modem, the microSD slot and the battery sense are on the board already; the three
peripherals here are what gets added to it.

```
                         LilyGO TTGO T-SIM7000G
                        (ESP32-WROVER-B + SIM7000G)
                    ┌───────────────────────────────────┐
                    │                                   │
   ADXL345 (GY-291)  │                                   │
   ┌──────────┐      │                                   │
   │ VCC ─────┼──────┤ 3V3                          GND ├──────┬──────┬───────┐
   │ GND ─────┼──────┤ GND                               │      │      │       │
   │ SDA ─────┼──────┤ 21  (I2C data)                    │      │      │       │
   │ SCL ─────┼──────┤ 22  (I2C clock)                   │      │      │       │
   │ INT1 ────┼──────┤ 32  (motion wake, ext1 any-high)  │      │      │       │
   │ INT2 ────┼──────┤ 34  (input-only: awake-time use)  │      │      │       │
   │ CS ──3V3 │      │                                   │      │      │       │
   │ SDO ─GND │      │                                   │      │      │       │
   └──────────┘      │                                   │      │      │       │
                     │                                   │      │      │       │
   Power switch      │                                   │      │      │       │
   ┌──────────┐      │                                   │      │      │       │
   │    ␣╱␣   ├──────┤ 33  (internal pull-up, ext0 wake) │      │      │       │
   │          ├──────┼───────────────────────────────────┼──────┘      │       │
   └──────────┘      │                                   │             │       │
                     │                                   │             │       │
   Yellow LED        │                                   │             │       │
   ┌──────────┐      │                                   │             │       │
   │ ──▶|──[R]├──────┤ 18  (GNSS status)                 │             │       │
   │          ├──────┼───────────────────────────────────┼─────────────┘       │
   └──────────┘      │                                   │                     │
                     │                                   │                     │
   Green LED         │                                   │                     │
   ┌──────────┐      │                                   │                     │
   │ ──▶|──[R]├──────┤ 19  (WiFi status)                 │                     │
   │          ├──────┼───────────────────────────────────┼─────────────────────┘
   └──────────┘      │                                   │
                     └───────────────────────────────────┘
```

| Peripheral | Pin | Notes |
|---|---|---|
| ADXL345 SDA / SCL | `21` / `22` | I2C. The GY-291 carries its own bus pull-ups; the firmware enables the internal ones too. |
| ADXL345 INT1 | `32` | **Motion wake.** The sensor's activity interrupt: push-pull, active high, and RTC-capable, so **ext1** (any-high) can wake the sleeping chip on it. No pull resistor is fitted — the firmware sets an RTC pulldown for the day the sensor is missing. See [Motion wake](#motion-wake). |
| ADXL345 INT2 | `34` | Reserved. Input-only, so awake-time interrupts only — which is all a second INT line needs to be. |
| Power switch | `33` | To **GND**. Internal pull-up, ext0 wake. |
| Yellow LED (GNSS) | `18` | Anode via series resistor; cathode to GND. **Active high.** |
| Green LED (WiFi) | `19` | Anode via series resistor; cathode to GND. **Active high.** |

**No discrete resistors are needed** for the build this was written for: the
switch uses the ESP32's internal pull-up, and the LEDs are pre-wired 3 V parts
with the resistor already in the lead. With bare LEDs instead, fit **1 kΩ** per
LED (≈1.3 mA — use 470 Ω if the unit sits behind smoked plastic, and never share
one resistor between two LEDs, because the lower-Vf one takes the current and the
other stays dark).

### Why these pins, and what had to move

The board leaves very little free. `2/13/14/15` are the microSD, `4/26/27` the
modem, `21/22` the I2C bus, `35/36` the battery and solar sense, `25` the modem's
DTR, `12` the onboard LED, `16/17` the WROVER's PSRAM and `6-11` the flash.

The **power switch** is the pin that constrains everything, because it needs two
properties at once: an **internal pull-up** (so the open state is defined without
a board resistor) and **RTC capability** (ext0 is the only thing that can wake the
chip on a *level*). Only `32` and `33` qualified, and both were occupied by the
ADXL345's interrupt lines. `0` and `12` are strapping pins — a switch held closed
on `0` at power-on drops the chip into download mode, and `12` held high breaks
the flash voltage selection — so neither is usable.

**ADXL345 INT2 therefore moved from `33` to `34`.** The move was forced: with
`INT_ENABLE` at its `0x00` reset default the ADXL drives both INT pins **LOW**
through a push-pull output, so a switch sharing `33` would have read "closed"
forever. `34` is a good home for it rather than a consolation prize — an
interrupt line is an input, `34` is input-only (which is exactly why nothing else
wanted it), and it needs no pull resistor because the sensor drives it. Both INT
lines stay wired and usable — INT1 is now the [motion wake](#motion-wake) line,
INT2 is still free. Two `static_assert`s in `Config.h` make sure the
switch can never be configured back onto either of them.

`18`, `19` and `23` are the remaining plain GPIOs with no strapping role; the
status LEDs take `18` and `19`. After all this, `23` and `39` are left free.

---

## Configuration

> ⚠️ **First-time setup — create your config file.**
> [`Config.h`](src/config/Config.h) holds your private WiFi and MQTT credentials
> and is **git-ignored** so it never reaches GitHub. The repository only ships
> the credential-free template [`Config.example.h`](src/config/Config.example.h).
> Before your first build, copy it and fill it in:
>
> ```bash
> cp src/config/Config.example.h src/config/Config.h
> ```
>
> Then edit `Config.h` and set at least `kWifiSsid` / `kWifiPassword`,
> `kMqttPassword`, and `kReceiverPublicKeyPem` (see
> [MQTT & end-to-end encryption](#mqtt--end-to-end-encryption) below). **Never
> commit `Config.h`** — keep real secrets only in the untracked copy.

> 💡 **Or let the dashboard write it for you.** A device's *Settings → Firmware
> configuration* tab renders a **complete `Config.h`** for that tracker — its id,
> topics, broker URI, receiver public key and current remote settings already
> filled in — with fields for your WiFi/MQTT secrets and a button that mints the
> delivery-ack key pair in your browser. Download it straight to
> `src/config/Config.h` and run `pio run`; nothing needs merging by hand. The
> secrets and the ack private key are spliced in locally and never reach the
> server. The same tab also lists every constant below, read-only.
>
> **Add, remove or rename a constant here and everything downstream follows by
> itself.** The API embeds this exact file — an MSBuild target stages a verbatim
> copy into
> [`API/CarPosAPI/Services/Provisioning/ConfigTemplate.h.txt`](../API/CarPosAPI/Services/Provisioning/ConfigTemplate.h.txt)
> on every build, because the API image is built with `../../API` as its Docker
> context and cannot read `ESP32/` — and rewrites the per-device constants in it
> *by name*, so one it does not name simply passes through with the value you set
> here. The dashboard's reference table is parsed out of that same rendered file.
> The one thing to remember: that staged copy is **committed**, so build the API
> (`dotnet build` in `API/`) in the same change and commit the refreshed file with
> it — warning `CARPOS001` says so if you forget, and the Docker build cannot
> regenerate it.

Everything tunable lives in [`src/config/Config.h`](src/config/Config.h):

| Setting | Default | Meaning |
|---------|---------|---------|
| `kModemUartPort` | `UART_NUM_1` | UART used for the modem (UART0 is the console) |
| `kModemTxPin` / `kModemRxPin` | `27` / `26` | T-SIM7000G factory pins |
| `kModemBaudRate` | `9600` | SIM7000G default; tried first at start-up |
| `kModemBaudCandidates` | `115200, 9600, 57600, 38400, 19200` | Fallback rates probed if the modem stays silent |
| `kModemPwrKeyPin` | `4` | PWRKEY (power on/off) |
| `kModemPwrKeyActiveLow` | `true` | PWRKEY polarity: `true` = idles HIGH, pulses LOW (most boards) |
| `kEnableGps/Glonass/Beidou/Galileo` | all `true` | Constellations to use |
| **`kGnssDebug`** | `true` | **Turn the serial debug report on/off** |
| `kSatelliteScanMs` | `3000` | How long to listen to NMEA when counting sats |
| `kFixAcquireTimeoutSeconds` | `180` | **Default** for `fix_timeout_s` — give up waiting for a fix after this long |
| `kFixPollStepMs` | `2000` | Gap between `AT+CGNSINF` polls while acquiring |
| `kGnssInitRetrySleepMinutes` | `10` | When the modem/GNSS cannot be brought up: report an `error` status (`gnss_init`), sleep this long, retry the boot |
| **`kFixAverageEnabled`** | `true` | **Publish the average of several readings instead of one raw fix** (see below) |
| `kFixAverageSampleCount` | `3` | Readings averaged after the discarded first one — also the exact number of reads attempted |
| `kFixAverageStepMs` | `1000` | Gap between those readings; do not go below the receiver’s 1 Hz solve rate |
| **`kAdxlEnabled`** | `true` | **Enable/disable the ADXL345 accelerometer** |
| `kI2cSdaPin` / `kI2cSclPin` | `21` / `22` | I2C data / clock GPIOs |
| `kI2cClockHz` | `400000` | I2C bus speed (fast mode) |
| `kAdxlI2cAddress` | `0x53` | ADXL345 address (CS→3V3, SDO→GND) |
| `kAdxlInt1Pin` / `kAdxlInt2Pin` | `32` / `34` | INT pins. INT1 carries the activity interrupt for the [motion wake](#motion-wake) (`kMotionWakePin`); INT2 is reserved. INT2 moved off `33` to free it for the power switch; see [Wiring](#wiring) |
| **`kAccelPeakEnabled`** | `false` | **Report the strongest per-axis reading of the interval instead of one instantaneous sample** (see below) |
| `kAccelSampleIntervalMs` | `500` | How often the sensor is sampled while peak tracking is on |
| **`kStatusLedsEnabled`** | `true` | **Enable/disable both status LEDs** (see [Status LEDs](#status-leds)) |
| `kGnssLedPin` / `kWifiLedPin` | `18` / `19` | Yellow (GNSS) and green (WiFi) indicator pins; `-1` drops one |
| `kStatusLedActiveHigh` | `true` | `true` = a HIGH level lights the LED (anode to the pin) |
| `kStatusLedTickMs` | `100` | How often the pins are refreshed — also the worst-case lag on a state change |
| `kStatusLedBlinkMs` | `500` | Half a blink period |
| **`kPowerSwitchEnabled`** | `true` | **Enable/disable the hardware run/sleep switch** (see [Power switch](#power-switch)) |
| `kPowerSwitchPin` | `33` | Switch to GND. Must be RTC-capable **and** have an internal pull-up |
| `kPowerSwitchRunLevel` | `0` | Level meaning "run" (`0` = closed to ground) |
| `kPowerSwitchDebounceMs` | `100` | How long a reading must hold steady to be believed |
| `kPowerSwitchPollMs` | `1000` | How often the switch is re-read while awake |
| **`kBatteryEnabled`** | `true` | **Enable/disable the battery monitor** |
| `kBatteryChargeSensePin` | `35` | Charge-sense ADC pin; reads ~0 while charging |
| `kBatteryChargeAdcThreshold` | `200` | Raw ADC counts below which = charging (report `0`) |
| `kBatteryEmptyMv` / `kBatteryFullMv` | `3300` / `4200` | Clamp ends of the Li-ion SoC curve (≤empty→1 %, ≥full→100 %) |
| `kBatteryVbatSensePin` | `35` | Pack voltage sense — the **same pin** as `kBatteryChargeSensePin`, read as a voltage here |
| `kBatteryDividerRatio` | `2.0f` | On-board divider ratio; the measured voltage is multiplied back up by it |
| `kBatteryWindowSampleMs` | `500` | How often the pack is sampled, for the whole time the device is awake — spreading the conversions this far is what makes a TX droop a minority of them (see [below](#why-the-window-is-spread-and-trimmed)) |
| `kBatteryOutlierMadFactor` | `3` | Discard a sample this many median absolute deviations from the window median. `0` disables the trim |
| `kBatteryNoReadingMv` | `2000` | Below this the pack is reported as absent, not as a flat cell |
| **`kBatteryReportFromMethods`** | `true` | **Publish the measured percent as `battery_pct`.** `false` goes back to `BatteryMonitor`'s own `AT+CBC` figure |
| `kUnplugFixTimeoutSeconds` | `60` | Extra acquire budget when the charger comes off and the cycle found no position. `0` disables it |
| **`kLowBatteryCutoffEnabled`** | `true` | **Shut down below the cut-off** (see [Low-battery cut-off](#low-battery-cut-off)); `false` runs until the pack browns out |
| `kLowBatteryCutoffMv` / `kLowBatteryResumeMv` | `3450` / `3650` | Stop below the first, start again at/above the second (hysteresis). Starting values — calibrate on your pack |
| `kLowBatteryRecheckMinutes` | `30` | How often a cut-off device wakes, radio off, to re-measure the pack |
| **`kWifiEnabled`** | `true` | **Enable/disable WiFi entirely** |
| `kWifiSsid` / `kWifiPassword` | — | **Your WiFi credentials (secret)** |
| `kWifiConnectTimeoutMs` | `15000` | Max wait for an IP before giving up |
| `kWifiMaxRetries` | `5` | Fast retries in a burst before it's deemed failed |
| `kWifiReconnectIntervalMs` | `30000` | Background reconnect interval after a failed burst |
| **`kMqttEnabled`** | `true` | **Enable/disable MQTT publishing entirely** |
| `kMqttBrokerUri` | — | Full broker URI; scheme sets transport + TLS (`wss://…`) |
| `kMqttUsername` | `admin` | Broker login name (not secret) |
| `kMqttPassword` | — | **Broker login password (secret)** |
| `kMqttClientId` | `GNSSXX` | Client id shown in the broker's logs |
| `kDeviceId` | `GNSSXX` | Device id placed inside each payload |
| `kTelemetryTopic` | `devices/GNSSXX` | Topic each fix is published to |
| `kMqttPublishAckTimeoutMs` | `8000` | How long to wait for the broker's QoS-2 delivery ack |
| `kMqttKeepaliveSeconds` | `60` | MQTT keep-alive; the broker fires the Last Will ~1.5× this after a silent drop. Must not exceed the broker's `max_keepalive` (120) |
| **`kStatusReportsEnabled`** | `true` | **Send online / offline / wake / motion status messages and arm the Last Will** (see [Status messages & Last Will](#status-messages--last-will)) |
| `kStatusTopic` | `devices/GNSSXX/status` | Topic for status messages **and** the Last Will — the broker ACL must grant the device **write** on it |
| `kStatusPublishTimeoutMs` | `3000` | How long one status publish may wait for the broker's QoS-2 ack |
| `kSdEventQueueFilePath` | `/sdcard/events.jsonl` | Where offline / wake / motion events wait while the broker is out of reach (sealed, one per line) |
| `kSdMaxQueuedEvents` | `10000` | Cap on that file (~1 KB each); past it the oldest events are dropped |
| `kReceiverPublicKeyPem` | — | **Receiver's RSA public key** (encrypts the payload) |
| `kConfigTopic` | `devices/GNSSXX/config` | Topic the **retained** settings message is read from |
| `kConfigFetchTimeoutMs` | `8000` | Wait for the retained config (covers connect + TLS) |
| `kDefaultConfigCheckSeconds` | `3600` | **Default** for `config_check_s` — awake-mode re-check interval |
| `kMinConfigCheckSeconds` / `kMaxConfigCheckSeconds` | `60` / `86400` | Clamps on `config_check_s` |
| **`kScheduleEnabled`** | `true` | **Evaluate the profile schedule on the device** (see [Device-side profile scheduling](#device-side-profile-scheduling)) |
| `kScheduleTopic` | `devices/GNSSXX/schedule` | Topic the **retained** schedule bundle is read from |
| `kMaxScheduleProfiles` / `kMaxScheduleRules` | `12` / `32` | Caps on one bundle; mirror `ScheduleRules` in the API |
| `kSdSchedulePath` | `/sdcard/schedule.json` | Cached schedule bundle (**plaintext**) |
| `kClockTrustSeconds` | `86400` | How long the GNSS-seeded clock may be trusted without a new fix; `0` = never expire |
| `kAckEnabled` | `false` | Wait for the API to confirm a fix was stored before dropping it |
| `kAckTopic` | `devices/GNSSXX/ack` | Topic the API publishes its delivery verdicts to |
| `kAckTimeoutMs` | `10000` | Wait for the API's verdict (covers decrypt + validate + DB write) |
| `kDeviceAckPrivateKeyPem` | — | **This device's RSA private key (secret)** — decrypts the acks |
| `kDefaultSendIntervalSeconds` | `1200` | Interval used until the broker says otherwise — the **standby** (parked) interval, since motion wake is on by default |
| `kDefaultSleepBetweenSends` | `true` | Sleep flag used until the broker says otherwise — the **standby** flag: a parked device deep-sleeps and the accelerometer wakes it |
| `kMinSendIntervalSeconds` / `kMaxSendIntervalSeconds` | `5` / `86400` | Clamps on a broker-supplied `interval_s` |
| `kMinFixTimeoutSeconds` / `kMaxFixTimeoutSeconds` | `15` / `3600` | Clamps on `fix_timeout_s` |
| `kMinQueueMaxFixes` / `kMaxQueueMaxFixes` | `100` / `100000` | Clamps on `queue_max_fixes` (~100 MB of envelopes at the ceiling) |
| `kMinRetryIntervalHours` / `kMaxRetryIntervalHours` | `1` / `720` | Clamps on `retry_interval_h` |
| `kMaxRetryMaxAgeHours` | `8760` | Upper clamp on `retry_max_age_h` (no floor — `0` means "never") |
| **`kSdEnabled`** | `true` | **Enable/disable the microSD store-and-forward queue** |
| `kSdSpiHost` | `SPI2_HOST` | SPI peripheral the card is wired to (HSPI) |
| `kSdPinMiso/Mosi/Sclk/Cs` | `2/15/14/13` | T-SIM7000G microSD SPI pins |
| `kSdMountPoint` | `/sdcard` | FAT mount point |
| `kSdQueueFilePath` | `/sdcard/queue.jsonl` | Line-delimited queue file (one envelope per line); its head offset lives in the sibling `.idx` |
| `kSdSettingsFilePath` | `/sdcard/settings.json` | Cached runtime settings (**plaintext**) |
| `kSdMaxQueuedFixes` | `20000` | **Default** for `queue_max_fixes` — cap on stored fixes; oldest are dropped past this |
| `kSdMaxBurstFixes` | `10` | Max envelopes per burst message (RAM/MQTT safety bound — see below) |
| `kBacklogFlushRetryMs` | `600000` | Pause after a backlog flush that achieved **nothing** (an MQTT reconnect cancels it) |
| `kBacklogFlushBudgetMs` | `30000` | How long one flush may keep draining before yielding to the poll loop; it resumes on the next poll |
| `kSdRetryFilePath` | `/sdcard/retry.jsonl` | Fixes the API **rejected**, awaiting a scheduled retry |
| `kRetryIntervalHours` | `24` | **Default** for `retry_interval_h` — wait between attempts on a rejected fix |
| `kRetryMaxAgeHours` | `168` | **Default** for `retry_max_age_h` — give up on a fix still refused after this long (`0` = never) |
| `kSdMaxRetryEntries` | `2000` | Cap on the retry file; oldest are dropped past this |
| **`kBootLogEnabled`** | `true` | **Enable/disable the boot log** (see [Boot log](#boot-log)) |
| `kSdBootLogPath` | `/sdcard/boot.log` | One line per boot (**plaintext**) |
| `kSdMaxBootLogLines` | `200` | Cap on the boot log; oldest lines are dropped past this |
| `kBootLogPrintLines` | `10` | How many previous boots are printed to serial at start-up |
| `kWakeGpioPin` | `33` | ext0 wake pin — **derived from `kPowerSwitchPin`**, not set independently. Armed only for the switched-off sleep, never for a timed one (see [Wake sources](#wake-sources)) |
| `kWakeGpioLevel` | `0` | Pin level that wakes the chip — **derived from `kPowerSwitchRunLevel`** |
| `kMinDeepSleepMs` | `1000` | Floor on a deep-sleep duration |
| **`kDefaultMotionWakeEnabled`** | `true` | **Default** for `motion.enabled` — motion wake is on until switched off from the dashboard (see [Motion wake](#motion-wake)) |
| `kDefaultMotionThresholdMg` | `188` | **Default** for `motion.threshold_mg` — wake threshold in mg, rounded to the sensor's 62.5 mg steps (`188` = step 3, 187.5 mg) |
| `kMinMotionThresholdMg` / `kMaxMotionThresholdMg` | `63` / `2000` | Clamps on `threshold_mg`: one step up to the sensor's ±2 g range |
| `kDefaultMotionSpeedKmph` | `3` | **Default** for `motion.speed_kmph` — a fix *strictly* faster than this counts as moving |
| `kMinMotionSpeedKmph` / `kMaxMotionSpeedKmph` | `1` / `50` | Clamps on `speed_kmph` |
| `kDefaultMotionWakeWaitSeconds` | `600` | **Default** for `motion.wake_wait_s` — how long a wake looks for a moving fix |
| `kMinMotionWakeWaitSeconds` / `kMaxMotionWakeWaitSeconds` | `30` / `3600` | Clamps on `wake_wait_s` |
| `kDefaultMotionStopWaitSeconds` | `900` | **Default** for `motion.stop_wait_s` — how long after the last moving fix the device stays in the moving set |
| `kMinMotionStopWaitSeconds` / `kMaxMotionStopWaitSeconds` | `60` / `7200` | Clamps on `stop_wait_s` |
| `kDefaultMovingSendIntervalSeconds` / `…SleepBetweenSends` / `…FixTimeoutSeconds` | `30` / `false` / `180` | **Defaults** for the three keys of `motion.moving`. Their clamps are the standby ones above — a setting means the same in either mode. The queue, retry and config re-check settings have no moving copy: one value serves both modes |
| `kMotionCheckPollMs` | `5000` | Gap between GNSS acquires while CHECKING for movement |
| `kMotionActivityPollMs` | `1000` | How often an **awake** standby device reads the accelerometer's activity latch |
| `kMotionWakeLowPowerSensor` | `true` | Drop the ADXL345 to its 25 Hz low-power rate (~40 µA instead of ~140 µA) while the ESP32 sleeps |
| `kMotionWakePin` | `32` | ext1 wake pin — **`kAdxlInt1Pin`**; a `static_assert` keeps it off the power switch's pin |
| **`kBluetoothEnabled`** | `true` | **Enable/disable known Bluetooth devices** (see [Known Bluetooth devices](#known-bluetooth-devices)). Needs MQTT, status reports and a command key |
| `kCommandTopic` | `devices/GNSSXX/cmd` | Topic the signed commands arrive on — the broker ACL must grant the device **read** on it |
| `kCommandPublicKeyPem` | — | The server's **public** key for this device's commands. Filled in by the dashboard; without it Bluetooth switches itself off |
| `kBluetoothName` | `Car tracker` | The name a phone shows for this device after pairing |
| `kDefaultBluetoothSearchEnabled` | `true` | **Default** for `motion.bluetooth.enabled` |
| `kDefaultBluetoothIntervalSeconds` | `600` | **Default** for `motion.bluetooth.interval_s` — from the start of one search to the next |
| `kMinBluetoothIntervalSeconds` / `kMaxBluetoothIntervalSeconds` | `60` / `86400` | Clamps on it |
| `kDefaultBluetoothSearchSeconds` | `60` | **Default** for `motion.bluetooth.search_s` — how long one search looks before it reports "nobody" |
| `kMinBluetoothSearchSeconds` / `kMaxBluetoothSearchSeconds` | `10` / `300` | Clamps on it |
| `kBluetoothPairingTimeoutMs` | `300000` | How long a pairing waits for the next step; the API uses the same 5 minutes |
| `kBluetoothPairingLingerMs` | `120000` | How long the device stays awake after a pairing, for a second attempt or the next device |
| `kBluetoothPollMs` | `1000` | How often an awake device looks for a command while waiting out an interval |

> All settings are `constexpr`, so when `kGnssDebug` is `false` the debug code
> is removed by the compiler — zero runtime cost in production. Likewise, when
> `kWifiEnabled` is `false` the WiFi connect code is dropped entirely, when
> `kMqttEnabled` is `false` the publish path is skipped, and when `kSdEnabled`
> is `false` the card is never mounted.
>
> The reporting interval and the sleep flag are the exception: they are **not**
> compile-time constants. Neither are the motion-wake settings. The values above
> are only the defaults a device falls back to — see
> [Remote settings](#remote-settings-broker--device) below.

---

## WiFi

WiFi runs in **station mode** and is fully optional, handled by the standalone
[`WifiManager`](src/wifi/WifiManager.h) class.

- **To enable:** set `kWifiEnabled = true` in `Config.h` and provide
  `kWifiSsid` / `kWifiPassword`. On boot, the app connects before starting GNSS.
  A failed connection is logged as a warning and tracking continues regardless.
- **To disable:** set `kWifiEnabled = false`. The WiFi stack is never
  initialised and the connect code is compiled out.
- **Device name on the network:** the tracker announces `kDeviceId` (e.g.
  `GNSS01`) as its DHCP hostname, so that is what the router's client list
  shows instead of the ESP-IDF default `espressif`. Change `kDeviceId` to rename
  it (letters, digits and hyphens, max 32 characters); note that this is also
  the device's MQTT identity.

Using it directly:

```cpp
#include "config/Config.h"
#include "wifi/WifiManager.h"

static WifiManager wifi(config::kWifiSsid, config::kWifiPassword,
                        config::kDeviceId, config::kWifiMaxRetries,
                        config::kWifiReconnectIntervalMs);

wifi.begin();                                  // init NVS + WiFi stack (once)
if (wifi.connect(config::kWifiConnectTimeoutMs)) {
    // wifi.isConnected() == true, we hold an IP
}

wifi.disconnect();                             // drop the link + stop the driver
```

> **Keeping secrets safe:** credentials live only in the git-ignored `Config.h`.
> The committed `Config.example.h` carries empty placeholders, so cloning the
> repo never exposes a network. Don't paste credentials anywhere else.

---

## MQTT & end-to-end encryption

Once a fix is read, it is published to an MQTT broker — but only *after* being
encrypted so that **the broker never sees a position**. Two independent classes
handle this, and [`TelemetryPublisher`](src/mqtt/TelemetryPublisher.h) glues
them together:

```
TelemetrySample ──(TelemetryPublisher formats)──► plaintext JSON
                ──(PayloadCrypto seals)─────────► encrypted envelope
                ──(MqttClient publishes)────────► broker topic  (devices/GNSSxx)
```

The plaintext JSON (before sealing) carries the position plus the optional
sensor fields; the field names match the API's `PositionPayloadDto` exactly:

```json
{"device":"GNSS01","latitude_deg":50.08,"longitude_deg":14.42,
 "speed_kmph":0.0,"altitude_m":210.0,"time_utc":"2026-07-23T10:00:00Z",
 "battery_pct":87,"accel_x_g":0.01,"accel_y_g":-0.02,"accel_z_g":0.99}
```

`battery_pct` (`0` = charging) and `accel_x/y/z_g` are **omitted** when their
sensor is disabled or a read failed, so an older decoder still parses the six
location fields it knows. The modem die temperature (`temp_c`) is no longer
read or sent; the API still accepts it from older firmware. The
raw pack millivolts are **not** on the wire — they stay on the serial console as
a curve-calibration aid only.

`battery_pct` is produced by [`BatteryReporter`](src/power/BatteryReporter.h)
from the measurement described under [Battery measurement](#battery-measurement)
— the calibrated **median** of the trimmed sampling window, scored with the
piecewise Li-ion curve. Three rules, and each protects something downstream:

| Situation | On the wire | Why |
|-----------|-------------|-----|
| Charger connected | `0` | The agreed sentinel; the API accepts it and the front end renders "charging". It is also the only honest answer — the sense pin is cut off from the cell on USB power, so the ADC has nothing to say. |
| A reading | that percent, floored at **1** | So a genuinely empty pack can never be read as the charging sentinel. |
| Neither | the field is **absent** | Never `-1`: the API validates `battery_pct` to `0–100` and rejects the **whole fix** — position included — on anything outside it. |

### Transport — `MqttClient`

[`MqttClient`](src/mqtt/MqttClient.h) wraps the ESP-IDF **esp-mqtt** client. The
scheme in `kMqttBrokerUri` selects the transport *and* whether the hop is TLS:

| URI scheme | Transport | Encrypted hop? |
|------------|-----------|----------------|
| `wss://host:port/path` | MQTT over WebSocket | ✅ (recommended) |
| `ws://host:port/path`  | MQTT over WebSocket | ❌ |
| `mqtts://host:port`    | MQTT over TCP | ✅ |
| `mqtt://host:port`     | MQTT over TCP | ❌ |

For the secure schemes the broker's certificate is verified against the built-in
CA bundle. The client connects and **auto-reconnects in the background**, so the
main loop never blocks on the network; it publishes each fix at **QoS 1** only
while `mqtt.isConnected()`.

### Payload encryption — `PayloadCrypto`

[`PayloadCrypto`](src/crypto/PayloadCrypto.h) applies hybrid **KEM-DEM**
encryption that mirrors the backend's
[`PayloadCryptoService`](../API/CarPosAPI/Services/Ingest/PayloadCryptoService.cs)
byte-for-byte:

1. A fresh random **AES-256** key is generated for every message.
2. The JSON payload is sealed with **AES-256-GCM** (12-byte nonce, 16-byte tag).
3. That one-time AES key is encrypted with **RSA-OAEP (SHA-256)** using the
   **receiver's public key** (`kReceiverPublicKeyPem`).

The published message is a compact JSON envelope:

```json
{"alg":"RSA-OAEP-SHA256+AES-256-GCM",
 "k":"<RSA-OAEP encrypted AES key>",
 "iv":"<12-byte GCM nonce>",
 "ct":"<AES-GCM ciphertext>",
 "tag":"<16-byte GCM tag>"}
```

Only the holder of the matching **private** key — the desktop companion — can
recover the AES key and read the position. The device only ever needs the
**public** key, which is not a secret.

> ℹ️ **The RNG and the public key are set up once**, on the first `encrypt()`
> call, and then reused for every message: seeding CTR_DRBG from the hardware
> entropy source and parsing the PEM are expensive in both time and *stack*, and
> doing them per fix was enough to overflow the main task's stack (see
> [Main task stack](#main-task-stack) below). CTR_DRBG reseeds itself as it is
> consumed, so each message still gets a fresh, unpredictable AES key and nonce.

### Getting the receiver's public key

The keypair is created by the backend when the device is registered, and the private
half never leaves it — it is stored encrypted at rest under the API's master key. Each
device has its own key, so compromising one never exposes the others.

Register the device in the dashboard (**Home → Add device**), then read the public key
back out of the generated firmware config block:

```
GET /api/devices/GNSS01/provisioning
```

The dashboard renders that block for you and offers it as a ready-made `Config.h`
download — see [`ProvisioningPanel`](../FE/src/components/ProvisioningPanel.tsx).

Copy the printed **public** key into this device's `Config.h`
(`kReceiverPublicKeyPem`, one C-string line per PEM line, each ending with `\n`)
and set `kDeviceId` / `kTelemetryTopic` to match (e.g. `GNSS01` /
`devices/GNSS01`). The desktop `read` mode then decrypts that device's traffic
automatically. Keep the matching `private.pem` safe — losing it means the
device's messages can no longer be read.

> **Two layers, on purpose.** TLS (`wss://`) protects the hop to the broker;
> `PayloadCrypto` *additionally* encrypts the payload end-to-end so the broker
> operator, and anyone on the path, only ever see ciphertext.

---

## microSD store-and-forward

A fix must never be lost just because the broker was briefly unreachable. Three
classes give the device a **persistent, encrypted outbox** on its microSD card,
coordinated by [`FixForwarder`](src/sdcard/FixForwarder.h):

```
GnssFix ──(TelemetryPublisher.sealFix)──► encrypted envelope
   link up, nothing queued  ──► publish [envelope] ──(QoS-2)─► ──(API ack)─► done
   link up, backlog present ──► queue it, then drain the queue in bursts
   link down                ──► FixQueue.enqueue → /sdcard/queue.jsonl
   API rejected it          ──► RetryQueue.add    → /sdcard/retry.jsonl

no fix at all, link up      ──► FixForwarder.flushBacklog() drains the card anyway
```

- **Same encryption as transmit.** What is stored is the *exact* envelope that
  would have been sent (`RSA-OAEP-SHA256 + AES-256-GCM`), one per line in
  `queue.jsonl`. A lost/stolen card therefore leaks nothing — the device holds
  only the public key and cannot even read back its own stored positions.
- **Append-only, with a head offset.** `queue.jsonl` is never rewritten to remove
  delivered entries. A sidecar, `queue.jsonl.idx`, records where the live region
  starts:

  ```
  queue.jsonl      [xxxx delivered xxxx][ live entries ................. ]
                                        ▲ head
  queue.jsonl.idx  head=12800000 count=421337
  ```

  Popping a burst moves `head` forward and rewrites nothing, so a pop costs
  *O(burst)* rather than *O(file)*. The dead prefix is reclaimed when the queue
  drains completely (the file is simply deleted — the normal end of an outage) or,
  failing that, by a compaction that only runs once the prefix is both over 32 MB
  **and** more than half the file. That threshold is what keeps the total copying
  across a whole drain linear overall instead of quadratic.

  The previous design rewrote the entire file on every pop, so the cost of
  draining a backlog grew with the square of its depth — which is what put a
  practical ceiling on `queue_max_fixes`. See [`FixQueue`](src/sdcard/FixQueue.h)
  and [`QueueIndex`](src/sdcard/QueueIndex.h).
- **A missing or damaged index is safe.** The queue falls back to reading from
  the top of the file and re-counting. That re-offers entries the API has already
  stored, which costs airtime but never a duplicate row — the API dedupes on
  `(device, fix time)`. The same property makes the crash window harmless: the
  sidecar is written *after* the in-memory head moves, so a power cut re-delivers
  rather than skips.
- **Format only if needed.** The card is mounted with `format_if_mount_failed`,
  so a blank/corrupt card is formatted once, but an existing queue **survives
  reboots** (fixes saved before a power cut are recovered and sent on boot).
- **Delivered means *stored*, not merely sent.** A fix leaves the queue only once
  **two** acks have arrived: the broker's **QoS-2** ack (`publishConfirmed`) and
  then the **API's verdict** (see [Delivery acknowledgements](#delivery-acknowledgements)).
  The broker ack alone proves nothing about the database — with `kAckEnabled`
  off, a fix the API rejects or never receives is still deleted. If either ack
  never comes the data stays on the card for the next attempt, and the healthy
  online path still never writes to the card at all.
- **Always a JSON array.** Every message — a single live fix or a drained
  backlog — is published as a JSON **array of envelopes** (`[env]` or
  `[env1,env2,…]`), so the subscriber always parses one shape. A long backlog is
  drained in several back-to-back bursts of up to `kSdMaxBurstFixes` so the
  array and MQTT buffer stay within the internal RAM.
- **The burst size is a memory budget, not a throughput knob.** One envelope is
  ~1 KB — over half of it the base64 RSA-3072-wrapped AES key, which every
  envelope carries separately — and a burst of *N* is held **three times over**
  at the moment of publish: the batch read off the card (kept alive so rejected
  fixes can be parked for retry), the joined JSON array (one *contiguous*
  allocation), and esp-mqtt's outbox copy (also contiguous, because QoS 2 must be
  re-sendable until PUBCOMP). Add the mbedTLS session buffers (~20 KB) and the
  WebSocket buffer, all in the same internal DRAM. At `40` that reached ~117 KB
  per burst and the outbox's ~39 KB contiguous request began failing outright
  (`outbox_enqueue: Memory exhausted`) once the heap was fragmented; `10` keeps
  the peak near 30 KB. Raising it costs no throughput worth measuring in return —
  bursts already fire back-to-back within `kBacklogFlushBudgetMs`, and each one
  is dominated by the broker and API ack waits, not by its size.
- **A refused publish reports why.** `MqttClient` bounds esp-mqtt's outbox
  (`outbox.limit`) so an oversized publish is refused cleanly instead of failing
  a raw allocation deep inside the client, and logs the payload size, the free
  heap **and the largest free block** — the pair that tells memory exhaustion
  apart from fragmentation.
- **A failed drain does not drag the retry queue down with it.** When a drain
  stops on a transport or card error, the retry drain is skipped: it would fail
  identically, and `takeDue()` lifts entries *off* the card before publishing and
  rewrites every one of them back on failure — a full rewrite of the retry file
  bought for nothing.
- **No card file is ever held in RAM.** Every `SdCard` helper streams — including
  `rewriteLines()`/`forEachLine()`, which `RetryQueue` walks its schedule with —
  so memory scales with one **line** and one **burst**, never with the backlog.
  This is load-bearing, not tidiness: the retry queue used to read and rebuild
  its whole file as a single `std::string`, and since `CONFIG_COMPILER_CXX_EXCEPTIONS`
  is off, the failed allocation aborted the device rather than throwing. It fired
  right after a long backlog drain, which is precisely when the heap is most
  fragmented *and* the retry file most likely to be busy. See
  [`RetryQueue.h`](src/sdcard/RetryQueue.h).
- **Sending does not need a position lock.** `FixForwarder::flushBacklog()` is
  called at the top of every cycle *and* after every GNSS poll (each
  `kFixPollStepMs`) while waiting for a fix, so a queued backlog leaves within
  seconds of MQTT reconnecting — even on a device that never gets a fix at all
  (parked in a garage, antenna unplugged). Without this a fixless cycle could
  never touch the card, and a car left indoors would sit on its backlog
  indefinitely. The call costs two in-memory comparisons when there is nothing
  queued or the broker is unreachable, so polling it is free on the healthy path.
- **A fixless flush drains the *whole* backlog, not one burst.** Flushes are
  paced on what an attempt **achieved**, never on whether it finished. An attempt
  that moved data off the card — or that simply spent its `kBacklogFlushBudgetMs`
  budget mid-drain — is repeated on the very next poll, so however deep the queue
  is it empties in back-to-back bursts a couple of seconds apart. Only an attempt
  that achieved *nothing* waits out `kBacklogFlushRetryMs`: a dead link, an
  unreadable card, or an API that has stopped answering (and that last one gets a
  few prompt retries first, because a verdict which merely arrived late is
  already held by the `AckWatcher` and clears the burst on the next try). An MQTT
  reconnect cancels the wait either way, since a reconnect is exactly the event
  worth retrying on. The reporting-cycle path (`process()`) is paced by the same
  rule and the same budget — previously it drained unbounded and ignored the
  pause entirely, which meant a link that could not take a burst was re-offered
  the identical burst once per cycle regardless.
- **The budget is why one flush cannot hog the loop.** A full 20 000-fix queue is
  500 bursts, i.e. minutes of publishing and ack-waiting. `kBacklogFlushBudgetMs`
  caps how long one call keeps going before it hands the CPU back to the GNSS
  poll and the remote-settings poll; the next call resumes exactly where it
  stopped, since everything confirmed has already left the card.
- **The clock caveat.** The GNSS UTC time is the device's only wall clock, and
  the `RetryQueue` schedule is measured in it. The modem reports that time as
  soon as it decodes any satellite — well before it can compute a position — so
  a fixless flush usually still has one. When it does not, the live queue still
  drains in full; only the retry file sits the cycle out, and a rejected fix that
  cannot be scheduled stays in the live queue instead of being dropped.

> ℹ️ **Wire format.** A message is a JSON *array* of envelopes (a single fix is just an
> array of one). The subscriber side handles that in
> [`EnvelopeCodec`](../API/CarPosAPI/Services/Ingest/EnvelopeCodec.cs), which iterates the
> array and decrypts each element independently.

To disable the card entirely, set `kSdEnabled = false`: the forwarder still
publishes live fixes, it simply cannot store the ones it misses.

---

## Delivery acknowledgements

**A QoS-2 ack from the broker only proves Mosquitto took the message.** It says
nothing about whether the API decrypted it, accepted it, and wrote a row. So on
its own it let a fix that was rejected — or that arrived while the API was down —
be deleted from the card and silently lost.

With `kAckEnabled = true` the API publishes an **encrypted verdict per envelope**
to `kAckTopic`, and a fix leaves the card only when that verdict says *stored*.

### How an envelope is matched to its verdict

`PayloadCrypto` adds a cleartext **`id`** (16 lowercase hex chars) to every
envelope, alongside `alg`/`k`/`iv`/`ct`/`tag`. It sits *outside* the ciphertext
deliberately: `FixQueue` stores the envelope verbatim, so the id survives deep
sleep and reboots and can still be matched against an ack days later. It names a
message, never its contents, so the broker learns nothing from it.

The ack itself is one envelope of the same shape, wrapping:

```json
{"device":"GNSS01",
 "stored":["9f2a7c41b8e05d36"],
 "rejected":[{"id":"77aa01ffbe24c185","reason":"TimestampOutOfWindow"}]}
```

`stored` merges *inserted* and *already present* — the device does the same thing
either way. Re-sending is safe: the API dedupes on `(device, fix time)`, so a
lost ack costs one duplicate delivery, never a duplicate row.

### The ack key runs the *opposite* way to the telemetry key

| | Telemetry (device → API) | Ack (API → device) |
|---|---|---|
| Device holds | `kReceiverPublicKeyPem` (**public**) | `kDeviceAckPrivateKeyPem` (**private**) |
| Server holds | the receiver private key | the device's ack public key |

That inversion is the whole security point: only firmware holding the ack private
key can read a verdict, so a compromised broker cannot forge one and make the
device delete undelivered fixes. It also means **the ack private key must never
reach the server** — generate the pair yourself and import only the public half:

```bash
openssl genpkey -algorithm RSA -pkeyopt rsa_keygen_bits:3072 -out GNSS01_ack_private.pem
openssl rsa -in GNSS01_ack_private.pem -pubout -out GNSS01_ack_public.pem
# in API/CarPosAPI:
dotnet run -- import-device-key --device GNSS01 --ack-public-pem GNSS01_ack_public.pem
```

Paste the **private** PEM into `kDeviceAckPrivateKeyPem` in your `Config.h`
(git-ignored), then delete the loose `.pem`.

### ⚠️ The broker ACL must grant the read

Mosquitto needs an explicit `topic read` rule before it will *deliver* to a
subscriber. Without it the SUBSCRIBE is still ACKed and every ack is silently
dropped — which looks exactly like a broken API, and makes every fix wait out
`kAckTimeoutMs`. The rules live in
[`Container/MQTTBroker/mosquitto/acl`](../Container/MQTTBroker/mosquitto/acl):

```
user GNSS01
topic read devices/GNSS01/ack

user carpos-api
topic write devices/+/ack
```

### Rejected fixes are retried, not dropped

A rejection goes to `kSdRetryFilePath` (`retry.jsonl`) with its first-seen time
and attempt count, and is re-offered every `kRetryIntervalHours` until it is
accepted or `kRetryMaxAgeHours` passes. This is worth doing because several
reject reasons are **server-side and self-clearing**: an unknown or deactivated
device starts working the moment its row is provisioned, and a decrypt failure
clears when the key is fixed. Only the age cap ever discards data, and it logs at
error level when it does.

The schedule is measured in **GNSS UTC time** — the only trustworthy wall clock
here, since `esp_timer` restarts across the deep-sleep reboot and there is no RTC
battery. A cycle with no valid GNSS time simply treats nothing as due.

A line that cannot be parsed is **kept**, counted and logged — never discarded.
cJSON returns the same `nullptr` for "malformed" as for "could not allocate", so
a line that fails to parse while memory is tight is most likely a perfectly good
fix; deleting it would be silent data loss, while keeping it costs a few hundred
bytes on a card with gigabytes. The `kSdMaxRetryEntries` cap is what eventually
clears them. Walking the file therefore takes two streaming passes — one to
decide, one to rewrite — and the second is skipped entirely when nothing came
due, which is the common cycle.

Set `kAckEnabled = false` to restore the old behaviour exactly: the broker ack
becomes the only confirmation, and nothing is written to `retry.jsonl`.

---

## Status messages & Last Will

A tracker that goes quiet used to leave nothing but a gap: a routine sleep, a
flat battery and a crash all looked the same from the dashboard. Now the device
says **why** it is leaving, **what woke it**, and **every step of motion wake**,
and the broker says it for the device when it cannot. Everything goes to
`kStatusTopic` (`devices/GNSS01/status`):

| Message | When | Sent by |
|---|---|---|
| `online` | once per new MQTT connection — the first one of a boot also carries `reset_reason` (`POWERON`, `BROWNOUT`, `PANIC`, `TASK_WDT`, `DEEPSLEEP` …, from [`BootJournal`](#boot-log)) | [`PresenceReporter`](src/mqtt/PresenceReporter.h) |
| `offline` + `sleep` (+ `sleep_s`) | before every timed deep sleep on the reporting interval — motion wake off, or between reports of a trip | [`DeepSleepController`](src/power/DeepSleepController.h) |
| `offline` + `sleep_no_motion` (+ `sleep_s`) | before a timed deep sleep in STANDBY with motion wake on — the car was found parked, the accelerometer is armed | `DeepSleepController` |
| `offline` + `power_off` | the [power switch](#power-switch) was turned off | `DeepSleepController` |
| `offline` + `battery_low` | the [low-battery cut-off](#low-battery-cut-off) fired | `DeepSleepController` |
| `offline` + `error` (+ `detail`) | a fault the firmware caught — today `gnss_init`, when the modem/GNSS cannot be started | `DeepSleepController` |
| `offline` + `connection_lost` | the **Last Will**: published **by the broker**, about 1.5 × `kMqttKeepaliveSeconds` after the session dies without a goodbye (crash, power cut, lost link) | Mosquitto |
| `wake` + `timer` / `accelerometer` / `power_switch` | once per wake from deep sleep, naming the source that fired (a power-on or a crash is not a wake — that is `reset_reason`) | [`ActivityReporter`](src/events/ActivityReporter.h) |
| `motion` + `checking` | the boot began a check for movement (an accelerometer or power-switch wake, a power-on — not a timer wake) | `ActivityReporter`, from [`MotionTracker`](src/motion/MotionTracker.h) |
| `motion` + `activity` / `motion_on` | a check began because the accelerometer tripped while awake / because a config switched motion wake on | `ActivityReporter` |
| `motion` + `moving` | a fix faster than `speed_kmph` — the trip started (not repeated for every fast fix) | `ActivityReporter` |
| `motion` + `no_motion` / `stopped` | back to STANDBY: a check found no movement / a trip stood still for `stop_wait_s` | `ActivityReporter` |
| `motion` + `motion_off` | a config switched motion wake off | `ActivityReporter` |
| `bluetooth` + `found` (+ `bt_found`) / `not_found` | a search for [known Bluetooth devices](#known-bluetooth-devices) is over; `detail` says what started it: `accelerometer` or `interval` | [`BluetoothReporter`](src/bluetooth/BluetoothReporter.h) |
| `bt_pairing`, `bt_removed` | a pairing session moved on; a device has been forgotten. Live only, never kept on the card | `BluetoothReporter` |

On a device that takes Bluetooth commands `online` also carries `cmd_nonce` and
`bt_known`. That one is repeated once a minute until the broker confirms it: without the
nonce the server cannot send this connection any command.

A parked car with motion wake on therefore logs, per accelerometer wake: `wake` →
`motion checking` → `motion no_motion` → `offline sleep_no_motion`. A timer wake
skips the check: `wake` → `offline sleep_no_motion`, with `motion moving` in
between only if its fix turns out to be fast.

Each one is built by [`StatusPublisher`](src/mqtt/StatusPublisher.h) and **sealed
exactly like a fix**, so the broker still sees only ciphertext and the API reuses
its envelope decoder. The plaintext:

```json
{"device":"GNSS01","type":"offline","reason":"sleep",
 "time_utc":"2026-10-09T12:00:00Z","battery_pct":57,"sleep_s":300}
{"device":"GNSS01","type":"wake","reason":"accelerometer",
 "time_utc":"2026-10-09T12:05:00Z"}
```

`time_utc` is only sent while the [device clock](#the-clock-and-why-it-expires) is
trusted, and the Last Will carries no time or battery at all — it is sealed once
at connect and published whenever the broker gives up. The API uses its own
receive time as an event's time, except for an event whose `time_utc` is well
in the past — one that waited on the card, below — and decides how serious each
reason is.

**Out of range: the event log.** MQTT runs over WiFi, and the moments worth
recording — the car starting to move, parking somewhere, sleeping there — happen
exactly where there is none. So everything except `online` goes through
[`EventLog`](src/events/EventLog.h): with the link up and nothing older waiting it
is published at once; otherwise it is appended to `kSdEventQueueFilePath`
(`/sdcard/events.jsonl`, sealed, one envelope per line — the same `FixQueue`
class as the fixes, in its own file) and drained **oldest first** in bursts of
`kSdMaxBurstFixes` the moment the link is back, **before** that connection's
`online` goes out. An event leaves the card on the broker's QoS-2 ack alone: the
API holds a persistent session on the status topic, and a status message it
rejects is rejected for good, so there is no API ack to wait for. With no card
and no link an event is dropped and logged. `online` stays live-only — replayed
later it would describe a connection long gone.

**Why it is reliable where it matters.** The goodbye is published with QoS 2 and
confirmed (`publishConfirmed`) *before* `MqttClient::stop()` sends a clean
DISCONNECT — and under MQTT 3.1.1 a clean DISCONNECT is exactly what makes the
broker discard the Last Will. So a planned sleep is never misreported as a lost
connection, and an unplanned drop always is. A device that cannot reach the broker
when it goes to sleep keeps the goodbye on the card instead.

**Why from the main task.** `publishConfirmed` waits for an ack the esp-mqtt event
task delivers, `PayloadCrypto`'s random generator is shared with the fix sealing,
and `MqttClient` has a single "last acked" slot — so the "online" announcement is
not sent from the CONNECTED event. Instead `MqttClient` counts connections, and
`PresenceReporter::service()` is called where the main loop already passes (after
the config fetch, at the top of each cycle, in every fix poll, and in each pass of
the interval wait), announcing any connection it has not announced yet.

### ⚠️ The broker ACL must grant the write — before you flash

Mosquitto checks the will topic against the client's **write** ACL, exactly like a
publish. Without the rule the Last Will is never delivered (and the CONNECT may be
refused). Add it to
[`Container/MQTTBroker/mosquitto/acl`](../Container/MQTTBroker/mosquitto/acl) and
redeploy the broker **first**:

```
user GNSS01
topic write devices/GNSS01/status
```

Known Bluetooth devices also need `topic read devices/GNSS01/cmd`; without it every command
is accepted by the broker and silently dropped.

Set `kStatusReportsEnabled = false` to send none of this and arm no will — the
device then behaves exactly as before.

---

## Remote settings (broker → device)

Seven things about the device are tunable at runtime, from the broker, without a
reflash: **how often it reports**, **whether it sleeps in between**, **how long it
chases a GNSS lock**, **how many undelivered fixes it keeps**, the two knobs of its
**rejected-fix retry policy**, and **how often it re-checks for its own settings**.
The device subscribes to `kConfigTopic` (`devices/GNSS01/config`) and expects a
small **plaintext** JSON document:

```json
{
  "version": 7,
  "interval_s": 60,
  "sleep_between": true,
  "fix_timeout_s": 180,
  "queue_max_fixes": 20000,
  "retry_interval_h": 24,
  "retry_max_age_h": 168,
  "config_check_s": 3600
}
```

| Field | Type | Meaning | Clamped to |
|-------|------|---------|------------|
| `version` | number | Server-assigned revision of this document. Not a setting — the device echoes it back in every report as `settings_version`, which is how the dashboard tells "published" from "actually running". | — |
| `interval_s` | number | Seconds between position reports. | `[kMinSendIntervalSeconds, kMaxSendIntervalSeconds]` |
| `sleep_between` | boolean | Power the modem down and deep-sleep the ESP32 between reports. | — |
| `fix_timeout_s` | number | How long to keep asking for a position before giving up on the cycle. | `[kMinFixTimeoutSeconds, kMaxFixTimeoutSeconds]` |
| `queue_max_fixes` | number | How many undelivered fixes the SD queue may hold before the oldest are dropped. | `[kMinQueueMaxFixes, kMaxQueueMaxFixes]` |
| `retry_interval_h` | number | Hours between attempts on a fix the API rejected. | `[kMinRetryIntervalHours, kMaxRetryIntervalHours]` |
| `retry_max_age_h` | number | Give up on a still-rejected fix after this long; `0` = never. | `[0, kMaxRetryMaxAgeHours]` |
| `config_check_s` | number | How often an **awake** device asks the broker to re-send this document. A backstop only — see [Staying in step](#staying-in-step). Ignored while `sleep_between` is on. | `[kMinConfigCheckSeconds, kMaxConfigCheckSeconds]` |

Any field may be omitted; what is absent is simply left as it was. That merge
behaviour is what keeps this firmware compatible with an older publisher that
only knows `interval_s` and `sleep_between`.

**Out-of-range values are clamped, never rejected** — a tracker in a field has
nobody to ask, and must keep reporting whatever nonsense it is handed. The API
enforces the same numbers by answering **400** instead, because a person at a
dashboard *can* be told to fix their input. If you change a bound in `Config.h`,
change it in the API's `DeviceConfigRules` too.

`queue_max_fixes` is a **count rather than a duration** on purpose: a queued line
is a bare encrypted envelope with no plaintext timestamp to age it by, and adding
one would write fix times in the clear onto a card that today leaks nothing. One
fix is queued per reporting cycle, so the dashboard converts the count into an
approximate span ("≈ 13.9 days at a 60 s interval") for the reader.

### The `motion` block

The same document carries an optional **`motion`** object: the switch for
[Motion wake](#motion-wake), its thresholds, and a **second set of reporting
values** for while the car is driving. Of the seven top-level keys above,
`interval_s`, `sleep_between` and `fix_timeout_s` are the **standby** set and
`motion.moving` is the same three again. The other four — `queue_max_fixes`, the
two `retry_*` keys and `config_check_s` — are **shared by both modes** and have no
moving copy.

```json
{
  "version": 8,
  "interval_s": 900,
  "sleep_between": true,
  "motion": {
    "enabled": true,
    "threshold_mg": 188,
    "speed_kmph": 3,
    "wake_wait_s": 600,
    "stop_wait_s": 900,
    "moving": {
      "interval_s": 30,
      "sleep_between": false,
      "fix_timeout_s": 180
    },
    "bluetooth": {
      "enabled": true,
      "interval_s": 600,
      "search_s": 60
    }
  }
}
```

| Field | Type | Meaning | Clamped to |
|-------|------|---------|------------|
| `motion.enabled` | boolean | Motion wake on. **On is the default.** With it off the standby set is the only set and every fix is published — the device behaves exactly as it did before this block existed. | — |
| `motion.threshold_mg` | number | Accelerometer wake threshold in milli-g. The sensor compares in **62.5 mg steps** (`THRESH_ACT`), so the firmware rounds to the nearest step: `63` is step 1, `125` step 2, `250` step 4. | `[kMinMotionThresholdMg, kMaxMotionThresholdMg]` (63–2000) |
| `motion.speed_kmph` | number | A fix **strictly faster** than this counts as moving. | `[kMinMotionSpeedKmph, kMaxMotionSpeedKmph]` (1–50) |
| `motion.wake_wait_s` | number | After a wake, how long to look for a moving fix before going back to standby. | `[kMinMotionWakeWaitSeconds, kMaxMotionWakeWaitSeconds]` (30–3600) |
| `motion.stop_wait_s` | number | How long after the last moving fix the device stays in the moving set. | `[kMinMotionStopWaitSeconds, kMaxMotionStopWaitSeconds]` (60–7200) |
| `motion.moving.*` | the three | `interval_s`, `sleep_between`, `fix_timeout_s`: same keys, same meaning and **the same bounds** as the top level. Any other key in here (an older publisher's moving queue or retry values) is ignored. | as above |
| `motion.bluetooth.enabled` | boolean | Search for [known Bluetooth devices](#known-bluetooth-devices). Does nothing while motion wake is off or no device is known. | — |
| `motion.bluetooth.interval_s` | number | From the start of one search to the start of the next, whether or not anybody was found. | `[kMinBluetoothIntervalSeconds, kMaxBluetoothIntervalSeconds]` (60–86400) |
| `motion.bluetooth.search_s` | number | How long one search looks before it reports "nobody". | `[kMinBluetoothSearchSeconds, kMaxBluetoothSearchSeconds]` (10–300) |

**It merges like everything else.** A partial `motion`, or a partial
`motion.moving`, changes only the keys it carries. So an older publisher that has
never heard of `motion` leaves the block exactly as it was (off, on a fresh
device), and older firmware ignores the key outright — which is what keeps both
directions compatible. A `motion` or `moving` that is not an object is logged and
ignored. The card copy always includes the block, even while the feature is off,
so thresholds somebody tuned are not forgotten across a reboot with no network.

**Schedule profiles and the override carry it too.** They are decoded by the very
same `SettingsCodec` (see [Device-side profile scheduling](#device-side-profile-scheduling)),
so a "Night" profile can switch motion wake off, or give it a longer wake window,
with no extra machinery. Adopting a change acts on it at once: switching the
block **on** starts a check for movement, switching it **off** drops straight
back to plain standby.

### Normally you do not publish this by hand

The dashboard owns these settings: the API stores every revision, publishes the
document retained, and shows whether the device has picked it up. See
[`../API/CarPosAPI/README.md`](../API/CarPosAPI/README.md). The command below is
for bench work and debugging.

### ⚠️ Publish it **retained**

```bash
mosquitto_pub -h jimajer.cz -t 'devices/GNSS01/config' -r \
              -m '{"version":7,"interval_s":60,"sleep_between":true}'
```

The `-r` (retain) flag is **not optional in practice**. With `sleep_between` on,
the device is only connected for a few seconds per cycle, so it will essentially
never be online at the moment you publish a live message. Retaining it makes the
broker replay the current config the instant the device subscribes — which is
exactly what it waits `kConfigFetchTimeoutMs` for on every boot.

### Why it is not encrypted

The fix payload is end-to-end encrypted because a position is private. This
document holds a cadence and a boolean — nothing a broker operator or a thief
with the SD card should not see. It travels inside the `wss://` TLS hop like
everything else, and is written to `/sdcard/settings.json` in the clear.

### Precedence

Where a *configuration document* comes from:

```
Config.h defaults  ←  /sdcard/settings.json  ←  retained MQTT config
   (weakest)              (survives reboot)         (strongest, wins)
```

On boot the device loads the cached file (falling back to the `Config.h` defaults
if the card is missing, the file absent, or its contents corrupt), then waits
briefly for the broker. Anything that arrives is validated, clamped, adopted, and
— only if it actually differs from what was already in force — written back to
the card. That cache is what lets a device that boots in a tunnel still know it
is meant to be sleeping.

That settles which *document* is in force. A second question sits on top of it —
whether the device's own schedule overrides that document at all — and
[`SettingsSelector`](src/settings/SettingsSelector.h) is the one place that
decides:

```
retained config document   ←   schedule-selected profile   ←   bundle override
    (the fallthrough)            (needs a trusted clock)       (strongest, wins)
```

Everything the schedule can fail at — no bundle, schedule disabled, a profile
that will not resolve, a clock too stale to trust — lands back on the config
document, which is exactly what this firmware did before schedules existed. See
[Device-side profile scheduling](#device-side-profile-scheduling) below.

### Staying in step

There is **one subscription** and **three ways** a document arrives through it.
All three end in `RemoteSettings::poll()` on the application task, so there is
exactly one parse → clamp → adopt → write-to-card path however the bytes got here.

| Path | When it fires | Latency |
|------|---------------|---------|
| **Push** — the broker delivers a live publish on the open subscription | the device is awake and connected when someone saves | **under a second** |
| **Retained replay on connect** — the broker re-sends the retained document on every SUBSCRIBE | cold boot, deep-sleep wake, reconnect after an outage | immediate on connect |
| **Periodic re-check** (`config_check_s`) — the device re-subscribes on purpose | every `config_check_s` while awake | ≤ `config_check_s` |

Push is the normal case and needs nothing from the device — it is already
subscribed. The retained replay is what covers a device that was **offline when
the change was saved**: nothing is lost, because the API publishes with the retain
flag and the broker holds the document indefinitely. `MqttClient` re-issues every
remembered subscription on each `MQTT_EVENT_CONNECTED`, which is required anyway
because the session is clean and the broker forgets us on every disconnect.

`RemoteSettings::resyncIfDue` is the third path, and it exists for one failure
mode: a live publish only reaches us over a connection that is genuinely alive,
and a half-open socket looks connected while delivering nothing. It is a **plain
re-SUBSCRIBE**, not an unsubscribe/subscribe pair — MQTT 3.1.1 §3.8.4 requires a
repeat SUBSCRIBE on an identical filter to re-send matching retained messages
*without* interrupting the flow of publications (`[MQTT-3.8.4-3]`), so it costs one
packet and has no window in which a live config could slip past.

**How the wait is structured, and why it is free.** Between reports the
application task blocks in `waitForUpdate`, which waits on a FreeRTOS event group
that `onMessage` signals from the esp-mqtt event task. A blocked task is a blocked
task — the same tickless idle and the same current draw as the plain delay it
replaces — but this one is also woken the instant a config lands. The wait is cut
into chunks of at most `config_check_s` purely so the re-check still happens on a
device whose reporting interval is hours long; each chunk boundary is one wake-up
and one SUBSCRIBE, and that is the whole ongoing cost.

Adopting a config mid-wait **re-times the cadence without disturbing it**: the
remaining time is recomputed from the fix that anchored the interval, so shortening
`interval_s` past what has already elapsed sends the next report at once, and
lengthening it simply extends the wait. No extra GNSS acquire, no extra airtime.
Switching `sleep_between` on mid-wait ends the wait immediately, so the device
sleeps promptly instead of staying awake for what could be another 24 hours.

**The acquire is the other place a config gets adopted.** Chasing a lock can take
minutes, and the per-fix-poll hook in the main loop polls `RemoteSettings` on
every step of it. It adopts the document *completely* — it takes it, moves the
loop's working settings onto it and pushes them through `SettingsApplier` — so a
change saved while the device is hunting for satellites is in force by the time
that cycle's report is assembled, and is reported as such. Doing only the first
of those three used to leave the report stamped with the previous revision, which
showed up in the dashboard as a change staying "pending" until the report *after*
the one that adopted it. The acquire already running keeps the `fix_timeout_s` it
was started with: a shortened timeout takes effect from the next cycle rather
than truncating a wait that is about to produce a lock.

**With `sleep_between` on none of this runs** — the radio and the CPU are off, so
there is nothing to push to and nothing to poll. Such a device gets its
configuration through the retained replay on every wake, which is why
`config_check_s` is documented as awake-mode-only. If that replay is slower than
the few seconds the wake allows for it, the document lands during the acquire
instead and the hook above still gets it into that wake's report.

In the other direction, every position report carries `settings_version`. The API
records it against the device row, so the dashboard can show whether a change it
published has actually been adopted — and, because the API keeps every revision,
*which* values the tracker is running while a newer one waits. The version is
stamped when the fix is **captured**, not when it is published, so a backlog
drained days later honestly reports the settings it was taken under.

Two gaps are inherent to echoing the revision inside telemetry rather than
acking it separately. A config that arrives *after* the sample is sealed but
before the publish finishes is reported next cycle — that sample really was
captured under the older settings. And a cycle that gets no fix publishes
nothing, so a device that cannot see the sky adopts its new configuration
silently and confirms it only once it gets a lock.

---
---

## Device-side profile scheduling

The dashboard lets a device be given named **profiles** — a complete set of the
seven runtime settings (and the motion-wake block), called "Night", "Weekend",
"Commute" — and weekly
**rules** that decide which one applies when. The device evaluates those rules
**itself**, against its own clock, from a bundle cached on the SD card.

**Why it is on the device.** It did not use to be. The server evaluated the rules
and simply republished a new configuration document whenever the winning profile
changed, which worked and required no firmware at all. The catch is that it only
worked *while the broker could reach the tracker* — and a car parked in an
underground garage overnight is precisely the case a low-power night profile
exists for. A device that cannot be reached is a device that never switches.

### The bundle

Published **retained**, QoS 1, plaintext, to `devices/<id>/schedule`:

```json
{
  "sched_v": 7,
  "enabled": true,
  "fallback": 0,
  "profiles": [
    { "slot": 0, "name": "Day", "interval_s": 60, "sleep_between": false,
      "fix_timeout_s": 180, "queue_max_fixes": 20000, "retry_interval_h": 24,
      "retry_max_age_h": 168, "config_check_s": 3600,
      "motion": { "enabled": false, "...": "..." } }
  ],
  "rules": [
    { "slot": 1, "days": 62, "start_m": 1320, "dur_m": 480, "prio": 100, "ord": 3 }
  ],
  "override": { "until": "2026-09-06T22:00:00Z", "interval_s": 30, "...": "..." }
}
```

| Field | Meaning |
|---|---|
| `sched_v` | Bundle revision. Bumped on every change; echoed back in every fix. |
| `enabled` | False turns device-side switching off — the config document takes over. |
| `fallback` | Profile slot used where no window covers the instant; `-1` for none. |
| `profiles[].slot` | Stable 0-based index, at most `kMaxScheduleProfiles` of them. |
| `profiles[].name` | For the serial log only. Nothing on the device keys off it. |
| `rules[].slot` | Which profile the window selects. |
| `rules[].days` | 7-bit weekday mask, **bit 0 = Sunday**. |
| `rules[].start_m` | Minute of the UTC day the window opens, 0–1439. |
| `rules[].dur_m` | Length in minutes, **end-exclusive**, may wrap midnight. |
| `rules[].prio` | Lower wins where two windows overlap. |
| `rules[].ord` | Tie-break rank; lower is older, and wins. |
| `override` | Values that beat the schedule until `until`. Absent when there is none. |

The value keys inside a profile — the seven, and the
[`motion` block](#the-motion-block) — are **deliberately identical** to the
configuration document's, so [`ScheduleCodec`](src/settings/ScheduleCodec.h) hands
each profile object straight to `SettingsCodec::decodeObject`. One decoder, one
set of bounds, and no second place for a profile and a config document to disagree
about what `interval_s` means. The override takes the same keys, so it can carry
a `motion` block as well.

Two encoding choices exist to keep the device's parser free of branches it could
get wrong: `fallback` uses `-1` rather than a JSON null, and `override` is
genuinely **absent** rather than null when there is none.

Profiles are addressed by **slot**, not by the dashboard's profile id. The slot
travels back inside every encrypted fix, and a 36-character identifier in that
position — on every report, for ever — would be a poor trade for something one
byte says as well.

**Decoding is all-or-nothing.** A partial configuration document is a legitimate
partial update; a partial bundle is corruption. A rule set missing its last entry
is not an incomplete schedule, it is a *different* one, and the device would
follow it with total confidence.

### The clock, and why it expires

This board has **no RTC crystal** (`CONFIG_RTC_CLK_SRC_INT_RC` — the internal RC
oscillator) and no NTP. `esp_timer_get_time()` restarts at zero on the deep-sleep
reboot, so every other deadline in this firmware is "microseconds since this
wake" and cannot be turned into a date. **A GNSS fix is the only wall clock on
the board**, and it only speaks when it has a lock.

[`DeviceClock`](src/util/DeviceClock.h) therefore:

* seeds from a fix (rejecting implausible dates — a modem that has powered up but
  not yet locked will cheerfully report 1980, and seeding from that would put
  every window on the wrong week while looking perfectly fresh);
* coasts between fixes on the ESP32's own timekeeping, which ESP-IDF restores
  across deep sleep, with the seed instant held in `RTC_DATA_ATTR` so it survives
  the reboot but **not** a battery pull;
* stops being trusted `kClockTrustSeconds` (default 24 h) after the last seed.

That expiry is the whole safety story. The RC oscillator is temperature-dependent
and drifts — minutes per day is realistic — so a device that stops seeing the sky
stops evaluating windows and falls back to the retained config document, letting
the server take over. Failing closed like that is what makes an on-device
schedule safe on hardware with no crystal.

### Switching on time

Two places make a boundary punctual rather than approximate:

* **The interval wait** is cut short at the next switch, as well as at
  `config_check_s`. A device that stays awake switches at the boundary itself.
* **The deep sleep** is capped at the next switch. Without it a device reporting
  hourly would start its 22:00 profile at 22:59, and the dashboard's timeline
  would be honestly wrong about the tracker.

**What that costs, precisely.** Waking from deep sleep runs a *whole* cycle —
modem, GNSS acquire, publish — because `app_main()` restarts from the top and has
no notion of a partial wake. So a switch costs one extra **report**, not merely
one extra wake: two or three a day on a typical schedule.

That is accepted rather than merely tolerated. The server verifies the schedule
from the `profile_slot` inside each report, so the report this produces is exactly
the one that confirms the switch happened — without it, a switch would go
unconfirmed until the next scheduled report, which on an hourly device could be
most of an hour. If the extra reports ever matter more than punctuality, the cap
is the two `secondsUntilNextChange` calls in `main.cpp` and removing them returns
the old behaviour.

`RemoteSchedule` and `RemoteSettings` share one [`UpdateSignal`](src/settings/UpdateSignal.h)
because a FreeRTOS task can only wait on one event group, and a bundle that had to
sit unnoticed until the next reporting interval would defeat the point.

### What the device reports, and what the server does with it

Every position payload carries `profile_slot` and `sched_v` alongside the existing
`settings_version` — stamped at **capture** time, like everything else in a
report, so a backlog drained after a weekend honestly says which profile each fix
was taken under. Both keys are **omitted together** when the schedule is not in
force, and the API reads that absence as "this device does not switch itself".

The server still evaluates the same rules, but to **check** rather than to drive.
It compares the reported slot against what the rules called for *at that fix's
time* — not at the present moment, which would make every switch look like a
failure on a device with a long interval — and writes a corrective revision only
when the two genuinely disagree. A device that agrees costs no writes at all.

A correction arrives as an **override in the bundle**, not just a new config
document: the device is evaluating its own schedule and would otherwise switch
straight back at the next boundary it computes. The override self-expires at that
boundary, so a correction costs one wrong stretch rather than pinning a tracker
to one profile until somebody notices.

### Backward compatibility

Nothing above changes `devices/<id>/config` or its schema by one character.
Firmware without this feature never subscribes to the schedule topic, never sends
`profile_slot`, and is driven by the server exactly as it always was — the API has
an explicit branch for it. Setting `kScheduleEnabled` to `false` compiles the
whole thing out and restores that behaviour on this firmware too.

### ⚠️ Parity with the API

[`ScheduleEvaluator`](src/settings/ScheduleEvaluator.h) is a port of
`API/CarPosAPI/Services/Scheduling/ScheduleEvaluator.cs` and **must produce
identical answers**. A disagreement does not show up as a wrong answer — it shows
up as the server "correcting" a device that was, by its own lights, right. Any
change to the semantics (minute-of-week numbering, the half-open window, the
priority tie-break, the boundary walk) has to be made on both sides in the same
commit.

This joins the two parity obligations that already existed: `SettingsCodec` ⇄
`DeviceConfigDocumentDto`, and `PayloadCrypto` ⇄ the desktop `crypto_box.py`.


## Using it in your own code

```cpp
#include "config/Config.h"
#include "crypto/PayloadCrypto.h"
#include "gnss/GnssModule.h"
#include "modem/Sim7000Modem.h"
#include "mqtt/MqttClient.h"
#include "mqtt/TelemetryPublisher.h"
#include "serial/SerialPort.h"

static SerialPort   serial(config::kModemUartPort, config::kModemTxPin,
                           config::kModemRxPin, config::kModemBaudRate);
static Sim7000Modem modem(serial, config::kModemPwrKeyPin);
static GnssModule   gnss(modem);

// Transport + encryption + the glue that publishes a fix.
static MqttClient         mqtt(config::kMqttBrokerUri, config::kMqttUsername,
                               config::kMqttPassword, config::kMqttClientId);
static PayloadCrypto      crypto(config::kReceiverPublicKeyPem);
static TelemetryPublisher publisher(mqtt, crypto, config::kTelemetryTopic,
                                    config::kDeviceId);

gnss.begin();                 // power on + enable engine + select constellations
mqtt.begin();                 // connects + auto-reconnects in the background

GnssFix fix;
if (gnss.readFix(fix) && fix.hasFix()) {
    double lat   = fix.position.latitudeDeg;
    double lon   = fix.position.longitudeDeg;
    double speed = fix.speedKmph;
    // fix.time.{year,month,day,hour,minute,second}

    if (mqtt.isConnected()) {
        publisher.publishFix(fix);   // format → encrypt → publish the envelope
    }
}

gnss.powerOffModule();        // lowest power until the next powerOnModule()
```

> `readFix()` gives you the raw reading, exactly as above. The firmware's own
> loop instead goes through
> [`FixAverager::acquire()`](src/gnss/FixAverager.h), which acquires a lock,
> discards that first fix and returns the mean of the next three — see
> [Averaged position reports](#averaged-position-reports).

### Power saving

The manual switches, if you are driving `GnssModule` yourself:

- `powerOffModule()` / `powerOnModule()` — switch the **entire modem** off/on
  via PWRKEY. Lowest current draw; re-enabling takes a few seconds (modem boot).
  Powering the modem off also cuts the active GNSS antenna's amplifier (the modem
  drives it from its own GPIO4) and the LTE PA.
- `disableGnss()` / `enableGnss()` — switch only the **GNSS engine**. Faster to
  toggle, but the modem itself keeps running (higher idle current).

---

## Deep sleep between reports

When the broker sets `"sleep_between": true`,
[`DeepSleepController`](src/power/DeepSleepController.h) takes over the end of
every cycle. The order matters, and it owns it:

0. **Status** — say why: an `offline` + `sleep` (or `sleep_no_motion`, when the
   car was found parked) message carrying how long the sleep will be, confirmed by
   the broker — or kept on the card when out of range (see
   [Status messages & Last Will](#status-messages--last-will)). It has to come
   first, while the link is up, and before step 1, whose clean DISCONNECT is what
   makes the broker discard the Last Will.
1. **MQTT** — `stop()`, so the broker sees a clean DISCONNECT rather than waiting
   out the keep-alive on a session that is already gone.
2. **WiFi** — stop the driver. ESP-IDF wants the radio *stopped* before deep
   sleep, not merely idle.
3. **Modem** — `powerOffModule()`. This is the big one: the GNSS engine, the
   antenna amplifier and the LTE PA all go down with it.
4. **microSD** — unmount, leaving a clean FAT and releasing the SPI pins.
5. **PWRKEY** — latch the pin at its idle level with `gpio_hold_en()` for the
   duration (the level comes from `Sim7000Modem::pwrKeyIdleLevel()`, so it
   follows `kModemPwrKeyActiveLow`). During deep sleep the digital IO matrix is
   powered down and pins float; a floating PWRKEY reads as a pulse and would
   switch the modem straight back on — undoing everything step 3 just achieved.
6. **Accelerometer** — only with [motion wake](#motion-wake) on and the car
   parked: arm the ADXL345's activity interrupt and the ext1 wake on its INT1
   pin, **last of all**. Its activity detection is AC-coupled against a reference
   taken at the moment it is armed, so that moment should be the quietest one —
   modem off, card unmounted, nothing drawing current.

`releasePinHolds()` undoes step 5 at the top of `app_main()`, before any driver
touches those pins again. It also hands the ext0 and ext1 pads back from the RTC
mux, so nothing reads the switch through a latched pull.

### It reboots, it does not resume

Deep sleep is not a pause. The chip **restarts**: `app_main()` runs from the top,
the card is remounted, WiFi re-associates, TLS re-handshakes, the subscription is
re-issued and the GNSS engine acquires from cold. Nothing on the stack or the
heap survives.

Budget for that. A cold GNSS acquisition alone can take 30 s or more (bounded by
`kFixAcquireTimeoutSeconds`), so at `interval_s = 60` the device spends most of
its cycle awake anyway and saves little. **Deep sleep starts paying off at
intervals of several minutes.** This is inherent to a full modem power-down, not
something the firmware can work around.

### Wake sources

The **RTC timer** is always armed for a timed sleep, for `interval_s` (of the set
in force) minus the time already spent since the position was captured — so the
cadence stays steady no matter how long publishing took, rather than drifting
later every cycle. If no fix was obtained this cycle, a fresh full interval is
started instead (otherwise a device that just spent `kFixAcquireTimeoutSeconds`
finding no satellites would be "late" the moment it gave up, and would
reboot-retry in a tight, battery-eating loop).

Two **external GPIOs** can wake the device as well, and which of them is armed
depends on **why** it is going to sleep:

| Sleep | Timer | ext0 — power switch (`33`) | ext1 — accelerometer INT1 (`32`) |
|---|---|---|---|
| Between reports (`sleep_between`), motion wake off | yes | **no** | no |
| Between reports, motion wake on, **STANDBY** | yes | **no** | yes — any-high |
| Between reports, motion wake on, **MOVING** | yes | **no** | no — a moving car would trip it at once ([why](#moving-and-sleeping-between-reports)) |
| Switched off (power switch open) | **no** | yes | no — off means off |

**ext0 is the power switch's.** `kWakeGpioPin` and `kWakeGpioLevel` are derived
from `kPowerSwitchPin` and `kPowerSwitchRunLevel` rather than set independently:
ext0 is one piece of hardware and cannot serve two signals. The matching internal
pull (down for level `1`, up for level `0`) is held through the sleep so a
floating input cannot wake the device at random.

**Timed sleeps never arm ext0.** They used to, at the switch's *run* level, and
that is a trap: a timed sleep happens with the switch **on**, so the pin is
already sitting at the run level — and ext0 is *level*-triggered. The chip woke
the instant it went down, which turned every `sleep_between` cycle into an
immediate reboot. A timed sleep now arms the timer (plus ext1 in STANDBY) and
nothing else. A switch thrown off during one is not missed: checkpoint 0 catches
it on the next wake (see [Power switch](#power-switch)).

**ext1 is the accelerometer's.** With [motion wake](#motion-wake) on and the car
parked, `sleepFor()` is handed a wake threshold and arms the ADXL345's activity
interrupt, then ext1 on its INT1 pin (`kMotionWakePin`, GPIO 32) in
`ESP_EXT1_WAKEUP_ANY_HIGH` mode — INT1 idles LOW and is active high. An RTC
pulldown is requested on the pin for the day the sensor is not there; a floating
ext1 pin would otherwise wake the device at random. If the sensor cannot be
armed the device still sleeps on the timer, which is always armed, so it can
never end up with no way back. Pins 34–39 are input-only with no internal pulls,
so a wake line there would need an external resistor.

`DeepSleepController::wakeCauseName()` reports which source fired (`timer`,
`ext0 GPIO`, `ext1 GPIO`), so the serial log — and the [boot log](#boot-log) —
tell you whether a wake was scheduled, the switch, or motion.

---

## Motion wake

A tracker that reports every few minutes while the car is parked wastes battery;
one that reports every few minutes while the car is *driving* loses the track.
Motion wake gives the device **two sets of the per-mode reporting settings** —
interval, sleep and fix timeout — and lets the car choose between them — slow, and asleep, while parked; fast while driving.
The ADXL345's **activity interrupt** is what wakes it when the car pulls away.

The threshold and the timings come from recorded fixes of the owner's own car and
are derived in [`docs/MOTION-WAKE-THRESHOLDS.md`](../docs/MOTION-WAKE-THRESHOLDS.md),
under one rule: **a missed trip is worse than a false wake**. Every default sits on
the sensitive side of that analysis.

It is **on by default** (`motion.enabled`, defaulting to
`kDefaultMotionWakeEnabled`): reporting every 30 s while driving and every 20 min
while parked is what the tracker is for. It can be switched off from the
dashboard. With it off nothing below applies: the standby set is
the only set, every fix is published and the accelerometer is never armed. It
needs `kAdxlEnabled`; with no working sensor the timer still wakes the device, so
motion mode degrades to "look for movement every interval" rather than failing.

### Two sets of settings

| Set | Where it comes from | In force |
|---|---|---|
| **Standby** | the config document's top-level `interval_s`, `sleep_between` and `fix_timeout_s` | while the car is parked |
| **Moving** | `motion.moving` — the same three keys, see [The `motion` block](#the-motion-block) | while checking for movement, and while driving |
| *(shared)* | the top-level `queue_max_fixes`, `retry_interval_h`, `retry_max_age_h`, `config_check_s` | always — see [Shared settings](#shared-settings) |

One class, [`ModeSettings`](src/settings/ModeSettings.h), serves both, with the
same bounds: that is what stops a setting from quietly meaning one thing parked
and another moving. [`MotionTracker`](src/motion/MotionTracker.h) is the only
thing that decides which set is in force; everything else asks it. A sensible
pairing is a long standby interval with `sleep_between` on, and a short moving
interval with it off — the defaults are 20 min parked and 30 s, awake, moving.

### The state machine

```
              [1] a non-timer wake             [3] a fast fix
  ┌─────────────┐ ───────────▶ ┌─────────────┐ ───────────▶ ┌─────────────┐
  │   STANDBY   │              │  CHECKING   │              │   MOVING    │◀─┐
  │ standby set │ ◀─────────── │ moving set  │              │ moving set  │──┘ [5]
  └─────▲───────┘ [2] expires  └─────────────┘              └──────┬──────┘
        │         (wake_wait_s)                                    │
        └──────────────────────────────────────────────────────────┘
                 [4] stop_wait_s passes with no fast fix
```

| | Transition |
|---|---|
| **[1]** | **A wake that hints at movement, or says nothing about the car**: the accelerometer, a power-on or reset, the power switch coming back on — or, for a device that stayed awake, its activity latch reading as set. Switching motion wake on in the settings does the same. Every one starts a *check*; none is trusted on its own to mean "moving". The **RTC timer is not one of them**: a timer wake stays in STANDBY and reports once (see [Timer wakes](#timer-wakes)). |
| **[2]** | The wake window (`wake_wait_s`) closes without a fast fix. A false wake — a door, someone leaning on the car — costs one window and no more. |
| **[3]** | A fix whose speed is **strictly greater** than `speed_kmph`. (A standby report that happens to see one goes straight to MOVING as well — the safety net for a trip the accelerometer missed. Not drawn.) |
| **[4]** | `stop_wait_s` passes since the last fast fix. |
| **[5]** | Every further fast fix pushes that deadline out to now + `stop_wait_s`. A fix with **no position** (tunnel, garage) renews nothing, so a device that loses the sky eventually settles — and the accelerometer wakes it again if the car is in fact still moving. |

- **STANDBY** runs the standby set. Asleep (standby `sleep_between` on) it has two
  wake sources: the RTC timer at the standby interval, and the accelerometer.
  Awake, it polls the accelerometer — see below. A timer wake stays here and
  reports once — see [Timer wakes](#timer-wakes).
- **CHECKING** runs the moving set but **never deep-sleeps**: the point of a check
  is to watch the receiver, and sleeping would throw away the lock it has just
  acquired. It acquires, waits `kMotionCheckPollMs` (5 s) and acquires again, for
  up to `wake_wait_s` counted from the wake itself, so boot, modem start-up and a
  cold GNSS start are all inside the window. The fix timeout is capped to what is
  left of it (never below one `kFixPollStepMs`): a lock arriving after the window
  has closed could not change the decision, it would only keep the device awake.
- **MOVING** runs the moving set and publishes every fix. If `moving.sleep_between`
  is on it deep-sleeps between reports — on the timer only; see
  [Moving and sleeping between reports](#moving-and-sleeping-between-reports).

### What gets published

| State | Published |
|---|---|
| STANDBY | every fix with a position, exactly as before motion wake existed |
| CHECKING | **only the first fix of the check** — it says where the car is and carries the battery reading. The rest only watch the speed. |
| MOVING | every fix with a position, slow ones at a traffic light included |

Two refinements. A fix faster than `speed_kmph` is **always** published, even if
the check's first fix has already gone out — it is the first report of the trip.
And a fix held back during a check is not a report, so it does not anchor the
reporting interval either (the log says `Fix while checking for movement: … km/h
- not published.`). A cycle that finds no position publishes nothing in any
state, as always.

The reason is one report per *wake*, not one per poll: a parked car checked every
few seconds for four minutes would otherwise queue dozens of near-identical
reports for a wake that found nothing.

### Awake in STANDBY: polling

With standby `sleep_between` off the device never sleeps, so INT1 wakes nothing —
no one is listening on the pin while the chip is up. Instead the interval wait
**reads the accelerometer's activity latch** (`INT_SOURCE`) every
`kMotionActivityPollMs` (1 s) over I2C. That is one register read a second, riding
the loop that already wakes this often for the power switch.

The interrupt is armed once, at rest, at the normal 100 Hz rate, and re-armed only
when the threshold changes or a trip has intervened: it is disarmed the moment the
device leaves STANDBY, so the next standby takes a fresh at-rest reference rather
than one from before the car moved. Activity cuts the wait short and the device
goes straight to an acquire — which is where the check begins. Note that this
mode saves nothing on the battery; it only reacts faster than the interval would.
The accelerometer pays for itself when standby `sleep_between` is on.

### Asleep in STANDBY

`DeepSleepController::sleepFor()` is handed the wake threshold and, after the modem
is off and the card unmounted, arms the accelerometer **as the very last step**. The
activity detection is **AC-coupled** on X, Y and Z: it compares against a reference
sample taken at the moment it is armed, so gravity and any parking slope cancel
out on whichever axis points down, and the sensor can be mounted any way up. That
reference should be a quiet sample, hence the order.

- The threshold is set in **mg** and rounded to the nearest of the sensor's
  62.5 mg steps (`THRESH_ACT`), clamped to 1–255 — `0` is the value the datasheet
  warns misbehaves. The default `63` is step 1, the most sensitive setting the
  data supports.
- The hardware compares per axis, not the vector magnitude, so a diagonal mounting
  sees a little less of a given push: at step 1 the effective threshold is
  0.0625–0.108 g depending on the mount. The analysis covers this.
- While the ESP32 sleeps the sensor drops to its 25 Hz low-power rate
  (`kMotionWakeLowPowerSensor`): about 40 µA instead of 140 µA, and 25 Hz still
  sees a car start.
- On the next boot `Adxl345::begin()` clears the latched interrupt — INT1 stays
  high until `INT_SOURCE` is read — and puts the sensor back to 100 Hz.
- If the sensor cannot be armed the device sleeps on the timer alone and says so.

### Moving and sleeping between reports

With `moving.sleep_between` on, MOVING deep-sleeps between reports on the **timer
only**. The accelerometer is *not* armed: a moving car would trip it the moment it
was armed, turning every sleep into an instant reboot.

The stop window has to survive that reboot, and neither obvious clock can carry
it. `esp_timer` restarts at zero on wake, and the wall clock *jumps* when
`DeviceClock` is first seeded from GNSS. So what crosses the sleep is not a
timestamp but a **remainder**: the time left on the window **with the sleep about
to be slept already subtracted**, written to RTC memory by
`MotionTracker::prepareForSleep()` right before the sleep (with the state and a
magic word, so a power-on's garbage is not mistaken for a record). The next boot
adds it to its own `esp_timer` and has a deadline again.

The remainder may come out negative — the window ended during the sleep. The
window then closes after that cycle's fix, unless that fix is itself fast, which
is exactly the check a moving device should make.

**Only a timer wake resumes MOVING.** Any other cause — the power switch, a reset,
a brown-out, the accelerometer — means something else happened and starts a fresh
check. The record is consumed on every boot, so a stale "moving" can never
outlive the sleep that wrote it.

### Shared settings

The set in force flips at every trip, and the storage settings must **not** follow
it: lowering the queue cap or the give-up age throws data away the moment it is
applied. `FixQueue` trims at once to a smaller cap, and `RetryQueue` abandons
anything older than a shorter give-up age — a car that parks twice a day would
delete undelivered fixes twice a day. So `queue_max_fixes`, `retry_interval_h`,
`retry_max_age_h` and `config_check_s` have **one value for both modes**: they live
on [`DeviceSettings`](src/settings/DeviceSettings.h), not in a `ModeSettings`, and
[`SettingsApplier`](src/settings/SettingsApplier.h) applies them without asking
which mode is in force.

### Timer wakes

A **timer wake does not open a wake window.** The accelerometer was armed for the
whole sleep and did not fire, so nothing says the car moved; waiting `wake_wait_s`
for it would only keep the modem and GNSS on for a parked car. The device stays in
STANDBY, takes one fix, publishes it and goes back to sleep.

The movement check is that fix. `onFix()` sends one faster than `speed_kmph`
straight to MOVING — the first report of the trip, `motion moving` in the history —
and from there it is the same as after an accelerometer wake: the moving set,
`stop_wait_s`, and the timer-only sleeps of
[Moving and sleeping between reports](#moving-and-sleeping-between-reports).
What a timer wake gives up is a trip that has not started *yet* when its fix is
taken and that the accelerometer also misses: that one is caught by the next timer
wake instead of inside the same window. A trip that carries on moving after the
fix still trips the accelerometer when it is armed for the sleep that follows.

Timer wakes after a sleep that had no accelerometer armed (a GNSS-init error
retry, a low-battery re-check, a sensor that failed to arm) are plain reports too;
their fix is still the movement check.

### What it costs

Only wakes that **hint at movement** — the accelerometer, a power-on, the power
switch — open a window, and each can cost up to `wake_wait_s` of modem and GNSS
time. Timer wakes cost a plain report. The accelerometer is the one to budget for:
the analysis found about two false wakes a day at the default 188 mg (step 3), each
costing up to a window — roughly 20 minutes a day.

The standby interval is measured from when a check **began** (the wake), not from
when it ended, so the standby cadence stays steady however long each check took.
If the standby `interval_s` is no longer than `wake_wait_s`, the next report is
already due when a check's window closes: the device sleeps only the minimum
(`kMinDeepSleepMs`), wakes on the timer and sends that report plainly, then sleeps
a full interval. It is one extra boot after each such check, not a device that
never sleeps.

The levers, in the order they are worth reaching for: a **higher `threshold_mg`**
(the analysis found every step from 63 to 188 mg catches the same trips after two
minutes, with fewer false wakes the higher it goes — 3.1 a day at step 1, 2.1 at
step 3 — but beyond step 3 it no longer recommends going);
a **shorter `wake_wait_s`**, at the price of missing a driver who sits in the car
for minutes before pulling away, which costs one extra wake cycle but never a trip.

### The power switch still wins

Nothing about the switch changes, and it has priority in every state: its
checkpoints run during CHECKING and MOVING like anywhere else. Switching off
sleeps with **ext0 alone** — the accelerometer is never armed for it, because off
means off. Switching back on is an ext0 wake, and like an accelerometer wake it
starts a check.

### How to verify on hardware

The motion log lines carry the tag `Motion`. On a bench, `wake_wait_s = 30` and
`stop_wait_s = 60` (their minimums) make a full cycle quick to watch.

1. **Switch it on** — from the dashboard, or by publishing
   `{"motion":{"enabled":true}}` retained (it merges). A device that is awake
   logs `CHECKING for movement for up to 600s (motion wake switched on).`; one
   that boots with it already on gives the reason for its wake instead
   (`power-on / reset`, `accelerometer wake`, …), and its `GNSS ready` summary line
   ends in `motion wake: CHECKING`.
2. **Sleep with the accelerometer armed.** Turn standby `sleep_between` on, with an
   interval longer than the window. Expect `Sleeping for 540s or until motion;
   modem and card going down first.`, then
   `activity interrupt armed on INT1: step 3 (187 mg), 25 Hz low power` from
   `Adxl345`, then `Motion wake armed on GPIO 32 (ext1, any high).` from
   `DeepSleep`. INT1 idles LOW on a meter.
3. **Wake it with a tap on the car.** The boot log shows `wake=ext1 GPIO`, and the
   log says `CHECKING for movement for up to 600s (accelerometer wake).` One report
   goes out; later fixes log `not published`; when the window closes:
   `no fix faster than the speed limit within the wake window - CHECKING ->
   STANDBY.` — and the device sleeps again.
4. **Wake it with the timer** by leaving it alone for one standby interval:
   `wake=timer`, then `STANDBY after a timer wake - one plain report, no wake
   window.`, one `Fix:` line and `Sleeping for …s or until motion` — no `CHECKING`
   line and no wait. If the car is moving at that moment the first fix instead logs
   `STANDBY -> MOVING (12.4 km/h).` and the device carries on as in step 5.
5. **Move it faster than `speed_kmph`** (a short drive): `CHECKING -> MOVING
   (12.4 km/h).`, then a report every moving interval.
6. **Stop.** After `stop_wait_s` with no fast fix:
   `stationary for the whole stop window - MOVING -> STANDBY.`
7. **With `moving.sleep_between` on**, each timer wake on a trip logs
   `MOVING resumed after a timed sleep (NNNs of the stop window left).`, and the
   sleep before it has no `or until motion` and no `Motion wake armed` line.
8. **The timed-sleep fix**: after any timed sleep the boot log reads
   `reset=DEEPSLEEP wake=timer` with a normal `prev_up=`. A run of
   `wake=ext0 GPIO` with a tiny `prev_up=` while the switch is on would mean ext0
   had been armed for a timed sleep again — see [Wake sources](#wake-sources).

A string of `wake=ext1 GPIO` boots while the car is parked is the threshold being
too low for where it is parked: raise `threshold_mg` (see the levers above).

---

## Known Bluetooth devices

Who is in the car? The device remembers up to 15 phones, watches and tags and looks for
them ([`src/bluetooth/`](src/bluetooth/)):

- **at once** when the accelerometer starts a check for movement;
- **every `interval_s`** (10 minutes) while the car is still being checked or moves,
  whether or not the last search found anybody. A trip that begins without the
  accelerometer — after a power-on, say — starts with its first fast fix;
- **not at all** while parked, and not while no device is known.

Every search ends up in the event history: found, and which, or nobody. Out of range it
waits on the SD card like the rest. If the *radio* fails nothing is reported, because
"nobody is here" would be a lie. Needs [motion wake](#motion-wake).

### How a device proves who it is

An address is easy to copy, so it is only used to find a device, never to believe it:

| Kind | How it is found | What counts as proof | Shown as |
|---|---|---|---|
| Phone, watch, headphones (Classic) | called by its address; it need not be visible | the link is encrypted with the key from the pairing | `secure` with a compared code, `weak` without (headphones have no screen) |
| BLE device that pairs | its broadcasts, also from a changing address | the same, over BLE | `secure` / `weak` |
| BLE tag that cannot pair | its broadcasts from its **fixed** address | nothing — anybody could copy it | `copyable` |

A device that answers under a known address but wants to agree on a **new** key is treated
as an impostor for the rest of that search. That also means: **if you delete "Car tracker"
in the phone's Bluetooth settings, the phone is no longer recognised.** Remove it on the
dashboard and pair it again.

A tag whose address *changes* and that will not pair cannot be recognised at all. Samsung
SmartTag and Apple AirTag are built that way on purpose, so that nobody can track them;
pairing one is expected to end in "not supported".

### Pairing

Started in the device's *Known Bluetooth devices* section on the dashboard, never here.
The device scans for up to 5 minutes, alternating between Classic and BLE; the dashboard
shows what is nearby. **A phone or watch must be visible: open its Bluetooth settings and leave that
screen on.** Once chosen, the same six digits appear on the phone and on the dashboard,
which acts as this device's screen. Comparing them is what keeps somebody in the next car
from slipping in between.

A sleeping device learns about the session when it next connects, and stays awake for 2
minutes after a pairing. A running search is called off for it and repeated afterwards.

### Commands are signed

Whoever can add a device can silence the red alert, so the broker must not be able to.
Every message on `kCommandTopic` carries an ECDSA P-256 signature that
[`CommandVerifier`](src/bluetooth/CommandVerifier.h) checks against
`kCommandPublicKeyPem`, along with the device id, a random nonce that is new for every
connection, and a rising sequence number. The format is in the
[API README](../API/CarPosAPI/README.md#known-bluetooth-devices).

The broker ACL must grant the read, or the commands are silently dropped:

```
user GNSS01
topic read devices/GNSS01/cmd
```

### Where the keys are

In this chip's flash (NVS), and nowhere else: not on the SD card, which can be taken out,
and not on the server. They are **not encrypted** there — somebody who takes the device
apart can read them, as they can the WiFi password. If the tracker is stolen, delete "Car
tracker" in the Bluetooth settings of every phone and watch: the key is then worthless.

There are two copies, because Bluedroid deletes a key as soon as a device claims not to
know it, and anybody can make that claim with a copied address.
[`BondVault`](src/bluetooth/BondVault.h) puts it back before every search.

### What it costs

- **Memory.** Controller and Bluedroid need over 100 kB, so the firmware now uses the
  WROVER module's PSRAM. Below 60 kB of free internal RAM the radio is not started and the
  log says so; everything else runs on.
- **The antenna is shared** with WiFi. During a search MQTT is slower; it does not stop.
- **Battery.** The radio is off outside searches and pairings, and the device stays awake
  for a search it has started (`search_s` at most, a little longer with many devices).
- **Two private Bluedroid functions** are used because ESP-IDF 5.3 has no public
  equivalent (see [`BluetoothStack.cpp`](src/bluetooth/BluetoothStack.cpp)). One more
  reason to leave the platform version pinned.

### How to verify on hardware

1. **Boot**: `Bluetooth: ready; 0 known device(s).` and no brown-out. The dashboard no
   longer says that the firmware lacks Bluetooth.
2. **Pair an Android phone** with its Bluetooth settings open. `BluetoothStack: radio up
   (… bytes of internal RAM free)`, the phone appears in the list, both screens show the
   same code, and the log ends with `pairing session over: paired.` Repeat it with the
   wrong answer: it must fail.
3. **Pair the watch** the same way.
4. **Try the tag** and note what the dashboard says.
5. **Lock the phone, close its Bluetooth settings** and tap the car. Within a minute:
   `search over: 1 of 2 known device(s) here.` This is the test that matters most.
6. **Switch the phone's Bluetooth off** and tap again: it is no longer found, and with
   nobody found the dashboard shows the red alert.
7. **Drive** with `interval_s` at 60 and look for one search a minute, for fixes that keep
   arriving meanwhile, and for the devices on the finished trip.
8. **Remove a device** on the dashboard: `device … forgotten.`; it is not found again.
9. **Restart** the tracker: the known devices are still there and still found.

---

## Debug output

With `kGnssDebug = true`, every read prints to the serial console, e.g.:

```
================ GNSS FIX ================
  Engine running : yes
  Fix status     : FIX
  UTC time       : 2026-06-23 12:00:00.000
  Latitude       : 48.123456 deg
  Longitude      : 17.123456 deg
  Altitude       : 210.5 m
  Speed          : 0.42 km/h
  Course         : 0.0 deg
  Sats in view   : 12
  Sats used      : 9
  HDOP/PDOP/VDOP : 1.1 / 1.4 / 0.9
=========================================
--------------- SATELLITES --------------
                     in view   tracked
  GPS     (USA)    :     8         6
  GLONASS (Russia) :     5         4
  BeiDou  (China)  :     6         3
  Galileo (Europe) :     4         2
  TOTAL            :    23        15
  Strongest signal : 44 dB-Hz
-----------------------------------------
---------------- SENSORS ----------------
  Battery        : 87 % (3892 mV)
  Accel X/Y/Z    : 0.01 / -0.02 / 0.99 g
-----------------------------------------
```

The **SENSORS** block is printed beneath the satellite table after **every fix
poll** while the device waits for a lock, so battery/accel are visible even
before a fix arrives. `Battery` shows the percent with the raw pack
millivolts in parentheses — a calibration aid for the Li-ion curve, and
deliberately **not** published — or `charging (sentinel 0)` while the charger is
connected, or `n/a` when the monitor is disabled or a read failed; `Accel X/Y/Z`
shows the raw ADXL345 sample in g, or `n/a`.

Once a lock arrives, three more **GNSS FIX** blocks follow about a second apart
with **no satellite table between them** — that is the averaging burst, which
suppresses the 3 s NMEA scan so its samples stay 1 s apart — and then one summary
line:

```
I (128412) FixAverager: Averaged 3 readings: 48.123457, 17.123454
I (128414) main: Fix: 48.123457, 17.123454  0.4 km/h
```

A partial burst says so instead (`Averaged 2 of 3 readings`), and each skipped
reading logs its own reason. See
[Averaged position reports](#averaged-position-reports).

**Read the two satellite columns carefully — they mean different things:**

| Column | Source | What it proves |
|--------|--------|----------------|
| **in view** | the receiver's stored **almanac** — where satellites *ought* to be given the rough time and last position | **nothing about signal.** A board with the antenna unplugged still reports 20+ in view |
| **tracked** | GSV entries carrying a **non-zero SNR** | real RF is arriving and being demodulated. This is the number that must reach 4 for a fix |

`Strongest signal` is the most diagnostic value in the whole report:

| dB-Hz | Meaning |
|-------|---------|
| `0` | no RF at all — antenna, u.FL socket, or antenna power |
| `< 25` | too weak to decode the ephemeris; **a fix will never arrive**, however long you wait |
| `25–35` | marginal — a fix is possible but slow |
| `35+` | healthy open-sky signal |

When the numbers indicate a problem the report appends the concrete next step,
so the log diagnoses itself rather than leaving you to interpret dB-Hz.

---

## Boot log

Every boot appends one plaintext line to `kSdBootLogPath` (`/sdcard/boot.log`)
and prints the recent history to the serial console, so plugging in USB after an
unexplained restart shows immediately what has been happening:

```
---------------- BOOT LOG ----------------
  #0039 reset=POWERON   wake=power-on / reset prev_up=?        heap=151204 bat=?
  #0040 reset=DEEPSLEEP wake=timer            prev_up=47s      heap=148012 bat=4130mV
  #0041 reset=BROWNOUT  wake=power-on / reset prev_up=52s      heap=147880 bat=4128mV
> #0042 reset=BROWNOUT  wake=power-on / reset prev_up=51s      heap=147904 bat=4119mV
------------------------------------------
```

`>` marks the boot now starting; the lines above it are read back off the card.

The same `reset=` value is also sent to the dashboard, inside the first `online`
status message of each boot (see
[Status messages & Last Will](#status-messages--last-will)) — that is how a crash
or a brown-out shows up there without anyone reading the card.

| Field | Meaning |
|-------|---------|
| `#NNNN` | Boot counter. Restarts at `#0001` whenever RTC memory is cleared. |
| `reset=` | `esp_reset_reason()` — `POWERON`, `BROWNOUT`, `PANIC`, `INT_WDT`, `TASK_WDT`, `DEEPSLEEP`, `SW`, `EXT`. |
| `wake=` | The deep-sleep wake cause, as before (`timer`, `ext0 GPIO` — the power switch, `ext1 GPIO` — a [motion wake](#motion-wake), `power-on / reset`). |
| `prev_up=` | How far the **previous** run got, in seconds. `?` when RTC memory did not survive it. |
| `heap=` | Free heap at boot. A number that falls across boots is a leak. |
| `bat=` | Pack millivolts at the previous run's last report. `?` when unknown. |

### Reading it

The `reset=` column is the one that matters, and `(RTC CLEARED)` is the tell:

| Line looks like | What happened |
|---|---|
| `reset=DEEPSLEEP wake=timer` | Normal `sleep_between` cycling. Nothing to see. |
| `reset=DEEPSLEEP wake=ext1 GPIO` | The accelerometer woke it: motion wake. A string of these while the car is parked means the threshold is too low for where it stands. |
| `reset=PANIC` / `TASK_WDT` repeating | A firmware crash loop. The panic backtrace precedes it on the console. |
| `reset=BROWNOUT` | The supply sagged past the detector. On battery this is the cell failing to deliver a current peak — see the pack note under [Troubleshooting](#troubleshooting-modem-did-not-respond-after-power-on). |
| `reset=POWERON` **+ `(RTC CLEARED)`** | The rail actually went away: a flat pack, a tripped protection FET, a pulled connector. **Not a crash.** |

That last distinction is the reason this exists. `RTC_DATA_ATTR` memory survives
deep sleep *and* CPU resets (panic, watchdog, software reset) but **not** a loss
of the rail — so whether the magic word is still there answers "did it reboot, or
did it lose power?", which the reset reason alone cannot.

### Cost and caveats

- **No flash wear and no extra power in the loop.** The running device only
  updates two words in RTC memory per report; the card is touched once per boot.
- The log is capped at `kSdMaxBootLogLines` (200 ≈ 14 KB) and the oldest lines
  are dropped past that, exactly like the fix queue.
- **`bat=` reads `?` for the run that lost power** — RTC memory went with it.
  That is not a gap in practice: the battery at the moment of death arrives
  through the encrypted position backlog on the card, which survives a flat pack.
  The boot log's unique contribution is the reset reason.
- With no card the block still prints this boot's line; only the history and the
  persistence are lost. The device carries on regardless, like every other
  SD-backed subsystem.

---

## Battery measurement

The published `battery_pct` is one number produced by one method, and the whole
difficulty is that the pack is measured on a rail the radios share.

[`BatteryWindowSampler`](src/power/BatteryWindowSampler.h) reads GPIO35 through
the on-board divider **every `kBatteryWindowSampleMs` (0.5 s) for the whole time
the device is awake**, on its own small task. Once per reporting cycle
[`BatteryMethods`](src/power/BatteryMethods.h) takes that window, throws out the
samples a transmit droop dragged down, takes the **median** of what survives,
calibrates it and scores it with a **piecewise Li-ion curve**.
[`BatteryReporter`](src/power/BatteryReporter.h) then turns that into the
payload's `battery_pct` — or into the `0` charging sentinel, or into nothing at
all; see its banner for the three rules.

> That method was not picked by taste. The firmware used to log **five** voltage
> sources scored by **three** state-of-charge models to a CSV on the card, next
> to the modem's own percentage, the charge-input pin and a voltage-trend
> detector, so the alternatives could be compared against a real pack over weeks.
> The calibrated median with the curve tracked it best, and it is the only one
> still computed — the diagnostic log and everything that existed only to feed it
> have been removed.

Set `kBatteryReportFromMethods` to `false` to publish `BatteryMonitor`'s own
`AT+CBC` figure instead — a one-line rollback if the ADC path ever drifts.

### Why the window is spread and trimmed

Under a SIM7000 transmit burst (~2 A) or a WiFi publish, VBAT sags for a few tens
of milliseconds. That is the whole reason the reported percent used to move
depending on what the radios happened to be doing when the pack was measured.

ADC conversions taken back to back finish in **microseconds**, so a sag that
coincides with them drags *every* sample down together — and neither an average
nor a median can reject what all the samples share. Two things fix that, and
neither works without the other:

- **Spreading** (`kBatteryWindowSampleMs`) puts the conversions on both sides of
  such a sag rather than inside it, which demotes the sag from *all* of the
  samples to a *minority* of them. The window spans the entire awake stretch:

  ```
  boot / deep-sleep wake                                      publish
     │                                                           │
     │ * * * * * * * * * * * * * * * * * * * * * * * * * * * * * │
     │ one conversion every 0.5 s                                │
     └───────────────────────────────────────────────────────────┘
          modem, WiFi, MQTT, config, GNSS acquire      taken + reset
  ```

  That covers the modem power-on, the MQTT connect and the whole fix hunt — every
  moment the rail actually moves — rather than a couple of seconds that had to
  guess their way into a quiet gap. A three-minute acquire puts *hundreds* of
  samples on both sides of every droop in it.
- **Trimming** (`kBatteryOutlierMadFactor`) then deletes that minority outright.
  Samples further than 3 median absolute deviations from the window median are
  discarded, and the median the published percent is scored from is taken over
  the survivors alone. Measuring against the window's *own* spread rather than a
  fixed millivolt threshold is what keeps this free of per-board tuning: a quiet
  pack keeps a tight window, a noisy one widens it by itself.

Two guards stop the trim misfiring. A perfectly quiet window can give a deviation
of zero, which would reject everything not exactly on the median — so the window
has a floor. And if fewer than **half** the samples survive, the full window is
used instead and a warning is logged: that is the pack genuinely collapsing, or a
sag that lasted the whole time we were awake, and there is no quiet majority to
fall back on.

**A long acquire cannot overflow it.** The fix budget is a runtime setting and
can be minutes, so the sample count is unbounded while memory is not. Keeping the
*first* N samples would describe the boot and ignore the acquire; a ring keeping
the *last* N would describe the minutes nearest the publish — precisely where the
radio traffic is, so it would weight the median *toward* the droops. Instead,
when the reservoir fills (256 samples, about two minutes) every second entry is
dropped and the sampling stride doubles, so the window stays a **uniform sample
of its whole span** at any duration, in fixed memory.

The measurement is taken **before** the publish, because taking it resets the
window: this cycle's own transmit droop then lands in the *next* window rather
than in the one being scored. Beyond that its position in the cycle no longer
matters — a window spanning the whole cycle has the droops in it either way, in
the minority, where the trim can delete them.

The cost is **no blocking at all**. The conversions happen on a background task
while the device is waiting for something else, so the ~2 s the old spread burst
spent on `vTaskDelay` before each publish is simply gone from the cycle.

### Three caveats before you trust a reading

- **On USB power the ADC reads ~0.** On the T-SIM7000G the sense pin is cut off
  from the cell whenever USB is connected ([LilyGO issue #128][lilygo128]) — a
  hardware fact, not a bug here. The reading falls below `kBatteryNoReadingMv`
  and is reported as **absent**, never as a flat pack; the charging sentinel
  covers that case instead.
- **The modem's TX bursts sag VBAT** — that is what the spreading and the trim
  above exist to reject. They are a *mitigation*, not a cure: a pack that sags
  for most of the time the device is awake still lands in the measurement, and
  the trim's "too few survivors" warning on the console is how it announces
  itself.
- **Without the eFuse ADC calibration there is no reading.** The raw count is
  never converted with a nominal full scale and published as if it were
  calibrated; the firmware warns and leaves `battery_pct` out of the payload.

[lilygo128]: https://github.com/Xinyuan-LilyGO/LilyGO-T-SIM7000G/issues/128

### Cost

One ADC conversion every 0.5 s and nothing else — no file, no extra modem
traffic. It runs on a 2 KB task that is asleep between conversions, and the
reporting path itself no longer blocks at all (the old spread burst cost ~2 s per
cycle). Memory is ~3 KB of `.bss`: the window's 256 raw counts and the trim's
scratch copy of them.

---

## Charger-disconnect report

On the T-SIM7000G the pack sense pin is **cut off from the cell whenever USB
power is connected** ([LilyGO issue #128][lilygo128]). That is why the ADC reads
~0 on charge, and it has a consequence: while the charger is in, the device
genuinely cannot know the battery level. It reports the `0`
sentinel, the front end says "charging", and the first true reading of a trip
only comes into existence the moment the charger comes off.

A cycle that gets a position publishes that reading by itself. A cycle that gets
**no** position publishes nothing at all — and a car parked in a garage may never
get one. So the firmware watches for the edge:

- [`ChargerWatcher`](src/power/ChargerWatcher.h) remembers the charge-sense
  verdict from one cycle to the next and reports the **present → absent**
  transition. Only the edge counts; a device that is simply running on battery
  fires nothing.
- The state lives in **RTC memory**, the same trick `BootJournal` uses, because
  with `sleep_between` on the chip reboots between reports and an ordinary static
  would be wiped every cycle — the edge could then never be seen at all.
- A state that did *not* survive — a real power cut, or a device's first ever
  boot — is treated as **unknown** and fires nothing. A tracker switched on
  already unplugged has not just been unplugged.
- On the edge, **and only when this cycle found no position**, one more acquire
  is spent chasing one (`kUnplugFixTimeoutSeconds`, default 60 s; `0` disables
  it). A fix means a normal report goes out carrying the fresh level.

If that acquire also comes back empty, **nothing is published**. Re-sending the
last known position instead would be pointless: the API dedupes on
`(device, fix_time)` and keeps the row it already has, so the new battery value
would be silently discarded — and the device would still be told the fix was
stored.

Detection is once per reporting cycle, so an unplug is noticed up to one interval
(60 s by default) after it happens.

---

## Low-battery cut-off

Without it the tracker ran until the cell browned out: a silent stop with nothing
on the dashboard but a gap, and a Li-ion cell taken all the way down to its
protection board every time. [`LowBatteryGuard`](src/power/LowBatteryGuard.h)
stops it first:

```
running ──(pack < kLowBatteryCutoffMv)──► "battery low" status ──► LATCHED, deep sleep
   ▲                                                                       │
   └──(pack ≥ kLowBatteryResumeMv, or charger connected)── boot re-check ◄─┘
                                                     every kLowBatteryRecheckMinutes
```

- **Detected on the cycle's own reading.** The cut-off uses the same calibrated,
  outlier-trimmed median as `battery_pct` (falling back to the modem's `AT+CBC`
  voltage), so a transmit droop cannot trip it. It is acted on **after** that
  cycle's report has gone out, so the last position before a shutdown is kept.
- **Says so, then sleeps on a timer alone** — ext0 cannot be armed (the switch sits
  at its wake level) and there is no motion wake: a flat pack is not fixed by the
  car moving.
- **Re-checks without starting anything.** The boot check runs right after
  checkpoint 0, before WiFi, the modem or MQTT exist: a spot burst of 16 ADC
  conversions on a quiet rail. Still low → straight back to sleep, a few tens of
  milliseconds awake and no radio time. Recovered → the latch clears and the device
  starts up normally (its "online" message shows it is back).
- **Two thresholds (hysteresis).** A pack relieved of the modem's load bounces
  back a little; one threshold would restart, sag and stop in a loop.
- **Charging always wins.** On USB power the sense pin reads as absent (see
  [Charger-disconnect report](#charger-disconnect-report)), which clears the latch
  and never cuts off. So does an ADC that cannot be read at all: the guard fails
  open — it protects the device, it must never be one more way tracking stops.
- **RTC-backed latch**, magic-word guarded like `ChargerWatcher`. A real power
  loss clears it, which costs at most one extra "battery low" report after a cold
  boot.

The default 3450 / 3650 mV are starting points with a margin above the cell's
protection cut-off — calibrate them on your pack. A cut-off found at the boot
spot check still starts the modem once (GNSS is brought up before MQTT), which is
what the margin is for. Set `kLowBatteryCutoffEnabled = false` to run until the
pack browns out, as before.

---

## Averaged position reports

A single GNSS solution carries several metres of noise, and the **first**
solution after a lock is the least settled of all — the receiver is still
converging when it first declares a fix. Publishing that one reading is what
makes a parked car's track wander.

So every report is built from **four positions instead of one**.
[`FixAverager`](src/gnss/FixAverager.h) acquires exactly as before, throws that
first fix away, and averages the next `kFixAverageSampleCount` readings:

```
   acquire ──▶ fix #1        DISCARDED  (first solution after the lock)
      1 s  ──▶ fix #2   ┐
      1 s  ──▶ fix #3   ├─▶  mean  ──▶  published, and stored on the card
      1 s  ──▶ fix #4   ┘
```

The discarded reading costs nothing extra: it is the fix the acquisition
produced anyway. **What it costs is ~3 s of awake time per cycle**
(`kFixAverageSampleCount × kFixAverageStepMs`), and never more — see the
partial-burst rule below.

**What is averaged, and what is not.** Latitude, longitude, altitude and speed
are meaned. Everything else — the **UTC timestamp**, course, the DOP figures,
satellite counts — is taken whole from the **last** accepted reading, so the
fields that are not averaged all come from one consistent solution rather than
being stitched together. The timestamp choice is load-bearing: the API dedupes
on `(device, fix time)` at second precision, so a report has to carry a real,
advancing UTC, and the freshest sample's can never collide with the previous
cycle's. Course is deliberately *not* averaged — it is a circular quantity, and
the naive mean of 359° and 1° is 180°, the exact opposite of the truth.

Longitudes are averaged as **differences from the first sample**, not as
absolutes, which is what keeps the result correct on the ±180° meridian (a plain
mean of −179.9 and +179.9 lands in the Gulf of Guinea).

**A short burst is normal, not an error.** A reading that comes back without a
fix is *skipped, never retried* — retrying would let a bad sky stretch the cycle
indefinitely — and so is one whose UTC repeats the previous sample, because the
modem solves at 1 Hz and re-reading inside the same second returns the identical
solution, which would silently weight it twice.

| Readings accepted | What gets published |
|---|---|
| 3 | the mean of the three |
| 2 | the mean of the two |
| 1 | that one reading |
| 0 | the acquisition fix, unaveraged — **a cycle never goes silent because the burst was unlucky** |

**The card holds the average too.** Averaging happens in place before anything
downstream sees the fix, so the SD queue and the retry queue carry the same
averaged position — no raw sample is stored anywhere, and an offline cycle stores
exactly the bytes an online one would have sent.

In a `kGnssDebug` build the burst reads with the NMEA satellite scan suppressed
(`readFix(fix, /*scanSatellites=*/false)`). That scan listens for
`kSatelliteScanMs` — 3 s — on every read, which would space the samples 4 s apart
and stretch the burst to a dozen seconds. The per-fix dump still prints, so the
log shows each sample followed by one `FixAverager` summary line.

Set **`kFixAverageEnabled = false`** to go back to publishing the raw
acquisition fix; the burst is then compiled out entirely.

---

## Peak accelerometer readings

The normal report carries **one instantaneous** accelerometer triple per cycle —
at a 60 s interval, one sample a minute. That says almost nothing about
what the car did: braking, cornering and potholes all happen *between* two
reports and are simply never seen.

Set **`kAccelPeakEnabled = true`** and
[`AccelPeakTracker`](src/sensors/AccelPeakTracker.h) starts a small background
task that samples the sensor every `kAccelSampleIntervalMs` (default 500 ms) and
keeps a running **per-axis maximum**. The ordinary report then carries that
maximum instead of a live reading, and the window restarts:

```
      report                                                  report
         │                                                       │
         │ * * * * * * * * * * * * * * * * * * * * * * * * * * * │
         │ each sample folded into the running max               │
         └───────────────────────────────────────────────────────┘
                       takePeak() → the report, window reset
```

**Nothing extra is published and nothing extra is queued** — it is the same one
report per `interval_s` as always, and the payload format is unchanged. Memory is
**O(1)**: one sample is kept, never a list, so the interval can be arbitrarily
long. The very first report after boot falls back to a live reading, since no
window has closed yet.

### Three things to know before you trust the numbers

| | |
|---|---|
| **The triple is a composite** | The three axes are tracked *independently*, so the reported X, Y and Z can come from three different moments — it is not a reading that ever occurred. The dashboard derives a magnitude as √(x²+y²+z²) from these, so **that line reads higher than any real sample**. Tracking the largest \|a\| and keeping that whole sample is the alternative; it was considered and not chosen |
| **Peaks clip at ±2 g** | The driver runs the sensor in its ±2 g range. Braking (~0.8 g) and cornering (~0.5 g) are comfortably inside; a sharp pothole saturates |
| **500 ms still under-samples** | The ADXL345 free-runs at 100 Hz, so a half-second poll sees **one sample in fifty** and misses most transients. `kAccelSampleIntervalMs = 100` is the value actually worth using — it costs one extra I2C read per 100 ms and nothing else. 500 ms matches the pack sampler's cadence (`kBatteryWindowSampleMs`), so both onboard sensors are read at the same rate |

`sleep_between` narrows what this can see: the chip is powered down between
reports, so the sampling task only covers the awake part of each cycle. The
firmware logs that once rather than overriding the server's setting.

Sharing the sensor with the main loop's `kGnssDebug` console block means two
tasks call `Adxl345::read()`, so that method takes a mutex (via
[`ScopedLock`](src/util/ScopedLock.h)); the accumulator inside the tracker takes
another. The pack sampler is the same shape one layer down: it reads the ADC
from its task while the main loop reads that very same GPIO35 as a charge flag,
so [`AdcSampler`](src/power/AdcSampler.h) guards its conversions and its pin
table too, and the sampler's reservoir takes a lock of its own. Nothing else in
the firmware became concurrent — the delivery path is still driven entirely from
the main task.

---

## Status LEDs

Two indicators, so the unit says what it is doing without a serial cable:

| LED | Blinking | Solid | Dark |
|---|---|---|---|
| **Yellow** (`kGnssLedPin`) | hunting a GNSS fix | locked | not searching — asleep, or the acquire gave up |
| **Green** (`kWifiLedPin`) | associating, or retrying in the background | connected, holding an IP | radio stopped |

The green LED keeps blinking for as long as the WiFi manager keeps retrying,
which — since it retries forever — means a unit parked out of range blinks for
the whole awake window. That is deliberate: "still looking" is the truth, and a
dark LED already means something else.

The two are driven differently, and the split is the interesting part.
The **GNSS state is pushed**: the main loop knows exactly when it starts an
acquire and exactly when one succeeds, so it calls `setGnss()` at those two
points. The **WiFi state is polled**: the connection comes and goes on the WiFi
driver's own event task at moments the main loop knows nothing about — and the
main loop is blocked inside `averager.acquire()` for minutes at a time, so it
could not forward those events even if it saw them. The indicator task therefore
reads [`WifiManager::linkState()`](src/wifi/WifiManager.h) on every tick.

That is also why the dependency points the way it does.
[`WifiManager`](src/wifi/WifiManager.h) stays ignorant of LEDs — it has to keep
working in a build with no indicators at all — so the presentation layer reaches
into it, never the reverse.

**Active-high wiring matters.** Each pin drives the LED's anode through a series
resistor with the cathode at ground. In deep sleep the digital pads go
high-impedance, and a high-Z source cannot light an LED, so the indicators go
genuinely dark on sleep with no hold logic, no RTC pad and nothing to undo on the
next boot. Wiring them the other way round would work electrically but would need
all of that, for nothing.

---

## Power switch

A plain mechanical switch between `kPowerSwitchPin` and **ground**. Closed means
run; open means sleep until it is closed again.

```
   switch closed  →  pin LOW   →  run normally
   switch open    →  pin HIGH  →  shut everything down, deep-sleep on ext0 only
```

The pin's **internal pull-up** supplies the open state, so no board resistor is
needed — which is exactly why the pin has to be one that *has* an internal
pull-up, and RTC-capable besides, since ext0 is the only thing that can wake the
chip on a *level*. See [Wiring](#wiring) for why that pair of requirements landed
on `33` and what had to move to free it.

Switching off while connected sends an `offline` + `power_off` status first (see
[Status messages & Last Will](#status-messages--last-will)), so the dashboard
shows "Switched off" rather than "Connection lost". A switch found off at boot
(checkpoint 0) has no connection to report on, and sends nothing.

### What "off" actually costs

**Expect ~1–2 mA, not microamps.** The T-SIM7000G has no rail the ESP32 can cut:
the board's LDO and charger IC stay powered no matter what the firmware does. On
an 18650 that is still months.

What the firmware *does* cut, it cuts completely — the same ordered shutdown a
timed sleep uses (see [Deep sleep between reports](#deep-sleep-between-reports)):
MQTT disconnects cleanly, the radio stops, the modem goes down via `AT+CPOWD=1`
(taking the GNSS engine and the active antenna's amplifier with it), the card
unmounts, the LEDs go dark, and the ESP32 deep-sleeps with **ext0 as the only
wake source** — no timer, so it stays down until the switch says otherwise, and
no accelerometer either: with [motion wake](#motion-wake) on, off still means
off. ext0 is armed for *this* sleep only; a timed `sleep_between` sleep never
arms it (see [Wake sources](#wake-sources)).

The pack's protection board and the charger are deliberately untouched: **charging
still works with the switch off.**

### Four checkpoints, so it feels immediate

A wake from the switch is a **reboot** — `app_main()` runs from the top — so a
switch that was only read once per cycle would be both slow to react and
expensive to bounce. It is checked at four points instead:

| # | Where | Why it exists |
|---|---|---|
| 0 | the first thing in `app_main()`, before WiFi, the card or the modem | A bounce costs ~2 s, not a full boot with a cold GNSS acquire |
| 1 | top of each cycle | Catches a switch thrown during the previous publish |
| 2 | inside the per-poll hook, and again after `acquire()` returns | A fix budget is up to an hour at its clamp; without this a unit switched off mid-hunt would keep hunting |
| 3 | inside the interval wait, capped at `kPowerSwitchPollMs` | Otherwise an hourly device would keep running for up to an hour after being switched off |

Checkpoint 0 has one wrinkle worth calling out. The modem keeps its own power
state across an ESP32 reset, so a brown-out or a re-flash can land there with it
still running and drawing more than everything else put together — but a blind
PWRKEY pulse would switch an *already-off* modem back **on**, which is the exact
opposite of the intent. So it probes with `isResponsive()` first and only powers
down a modem that answers.

Checkpoint 0 is also what catches a switch thrown off during a *timed* sleep.
Those sleeps arm the timer (and, with motion wake, the accelerometer) but never
ext0, so the chip is not woken by the switch: it comes back at the next wake,
finds the switch open and goes straight down again.

Checkpoint 2 is why
[`GnssModule::waitForFix()`](src/gnss/GnssModule.h)'s per-poll hook returns a
`bool`: returning `false` abandons the acquisition immediately, exactly as a
timeout would.

### It cannot brick itself

Two guards, because "asleep with no way back" needs a pack pull to undo:

- **`static_assert`s in `Config.h`** tie `kWakeGpioPin`/`kWakeGpioLevel` to the
  switch's own pin and level (ext0 is one piece of hardware and cannot serve two
  signals — the accelerometer's [motion wake](#motion-wake) uses ext1 instead),
  and forbid the switch from sharing either ADXL345 INT pin — the sensor drives
  those push-pull, so a switch there would read the accelerometer.
- **A fallback timer at runtime.** If ext0 cannot be armed for any reason,
  [`DeepSleepController`](src/power/DeepSleepController.h) arms a 60 s timer
  instead and says so loudly in the log, rather than sleeping with nothing.

Set `kPowerSwitchEnabled` to `false` and the device always runs, exactly as it
did before.

---

## Build & flash

```bash
cp src/config/Config.example.h src/config/Config.h   # first time only, then edit
pio run                 # compile
pio run -t upload       # flash
pio device monitor      # watch the serial output (115200 baud)
```

> **Note:** the PlatformIO env is `ttgo-t7-v14-mini32` (same ESP32-WROVER-B
> module as the T-SIM7000G). The board name only affects flash/RAM layout, not
> the modem pins, which are set in `Config.h`.

### Flash usage / size

The full firmware (WiFi + lwIP + the mbedTLS/TLS stack for `wss://`) is large.
Out of the box ESP-IDF only gives the app a **1 MB** partition, which WiFi and TLS alone
fill, and the Bluetooth stack needs more than the stock "large" layout's 1.5 MB. The
project tunes these settings to fix this:

| Setting | Where | Default | Now | Why |
|---------|-------|---------|-----|-----|
| Partition table | [`platformio.ini`](platformio.ini) `board_build.partitions` | `partitions_singleapp.csv` (1 MB app) | **[`partitions.csv`](partitions.csv)** (3.9 MB app, 88 kB NVS) | Biggest win. One app slot over the whole flash: there are no over-the-air updates. NVS is larger than stock because it holds the Bluetooth pairing keys twice. |
| `CONFIG_ESPTOOLPY_FLASHSIZE` | [`sdkconfig.defaults`](sdkconfig.defaults) | `2MB` | **`4MB`** | The board actually ships with 4 MB flash — the stock config wasted half of it. |
| `CONFIG_COMPILER_OPTIMIZATION_*` | [`sdkconfig.defaults`](sdkconfig.defaults) | `DEBUG` (`-Og`) | **`SIZE`** (`-Os`) | Smaller code (~10–15%). |
| `CONFIG_NEWLIB_NANO_FORMAT` | [`sdkconfig.defaults`](sdkconfig.defaults) | off | **on** | Links the compact "nano" `printf`/`scanf`. |

### Main task stack

```
CONFIG_ESP_MAIN_TASK_STACK_SIZE=12288   # sdkconfig.defaults; stock is 3584
```

`app_main()` is not just wiring — the whole tracking loop runs on the **main**
task, so every RSA-OAEP encryption in [`PayloadCrypto`](src/crypto/PayloadCrypto.h)
happens on that task's stack. A single mbedTLS modular exponentiation on a
3072-bit key costs a few kB by itself, with the SD-queue and MQTT publish calls
stacked on top. With the stock 3584 B the **first fix** reliably panicked:

```
I (24150) main: Fix: 50.541373, 13.711591  0.0 km/h
***ERROR*** A stack overflow in task main has been detected.
```

12 KB leaves comfortable headroom (RAM is not the constraint on this board —
the build uses under 3% of it). If you switch to an RSA-4096 receiver key, keep
this at 12 KB or above.

[`AccelPeakTracker`](src/sensors/AccelPeakTracker.h) and
[`BatteryWindowSampler`](src/power/BatteryWindowSampler.h) run on their own
tasks, but each only does one sensor read and a handful of stores per tick — no
crypto, no files — so 2 KB is plenty for both. Those tasks only exist while
`kAccelPeakEnabled` / `kBatteryReportFromMethods` are on.

### Long filenames on the SD card

```
CONFIG_FATFS_LFN_HEAP=y     # sdkconfig.defaults; stock is CONFIG_FATFS_LFN_NONE
CONFIG_FATFS_MAX_LFN=255
```

FatFs ships with long-filename support **off**, which limits the card to classic
**8.3** names. Every file this firmware uses breaks that rule —
`queue.jsonl` (5-char extension), `settings.json` (4-char), the queue's head-offset
sidecar `queue.jsonl.idx` (two dots), and the sibling `.tmp` files
[`SdCard`](src/sdcard/SdCard.h) stages writes through (`queue.jsonl.tmp` — two
dots again). With LFN off the card mounts perfectly and then
every `fopen()` fails with `ENOENT`, because FatFs rejects the *name*, not the
card:

```
E (281850) SdCard: append: cannot open /sdcard/queue.jsonl
E (281850) FixForwarder: offline and SD queue write failed - fix lost
```

This is easy to miss for two reasons: the healthy online path in
[`FixForwarder`](src/sdcard/FixForwarder.h) never writes to the card, so the
queue only breaks during an outage; and the settings cache fails *silently* —
[`SdCard::readLines()`](src/sdcard/SdCard.h) treats "cannot open" as "no file
yet", so the device just falls back to the `Config.h` defaults on every boot.

`LFN_HEAP` keeps the name buffer on the heap rather than the (already tight)
main-task stack. If you ever turn LFN back off, rename both files to 8.3 **and**
change the temp-file naming to replace the extension instead of appending
`.tmp`.

> ⚠️ **Changing `sdkconfig.defaults` may not regenerate the sdkconfig.**
> PlatformIO does not always notice the edit. If `sdkconfig.ttgo-t7-v14-mini32`
> still shows the old value, delete that generated file and run `pio run` again.

> ⚠️ **The partition table lives in `platformio.ini`, not sdkconfig.**
> PlatformIO's ESP-IDF builder picks the partition CSV from
> `board_build.partitions` and **ignores** `CONFIG_PARTITION_TABLE_*`. Setting it
> only in sdkconfig has no effect on the size check or the flashed layout.
> The sdkconfig options are kept in [`sdkconfig.defaults`](sdkconfig.defaults) so
> they survive a `menuconfig` run or a framework upgrade.

With Bluetooth the firmware takes about **1.7 MB** (1 707 kB of 4 063 kB, 42 %; it was 1 073 kB without). After pulling a change of the
partition table do a clean rebuild, and **erase the flash once** so that nothing of the
old layout is left where NVS now is:

```bash
pio run -t fullclean
pio run -t erase       # once, when coming from partitions_singleapp_large.csv
pio run -t upload
```

Erasing loses nothing that matters: settings and queued fixes are on the SD card. It does
forget the known Bluetooth devices, which then have to be paired again; the dashboard marks
them as such on the next connection.

### PSRAM and instruction RAM

Bluetooth, WiFi and a TLS handshake together do not fit into the ESP32's internal RAM, so
[`sdkconfig.defaults`](sdkconfig.defaults) switches the WROVER module's PSRAM on
(`CONFIG_SPIRAM`). `CONFIG_SPIRAM_IGNORE_NOTFOUND` keeps a board without it booting; it
then tracks as usual but may refuse to start the Bluetooth radio. GPIO16 and 17 belong to
the PSRAM and must stay unused.

Two options guard the internal RAM that is left. `CONFIG_SPIRAM_MALLOC_ALWAYSINTERNAL=4096`
sends large buffers such as those of TLS to PSRAM, but lets them fall back to internal RAM;
`CONFIG_MBEDTLS_EXTERNAL_MEM_ALLOC` would not, and a board without PSRAM could then not
even connect. The WiFi buffer counts undo the higher defaults that come with PSRAM.

Instruction RAM is the tighter limit: the Bluetooth controller alone takes about 31 KB of
its 128 KB. `CONFIG_FREERTOS_PLACE_FUNCTIONS_INTO_FLASH` and
`CONFIG_RINGBUF_PLACE_FUNCTIONS_INTO_FLASH` make room by running the functions that no
interrupt needs from flash. If a linker ever says `region 'iram0_0_seg' overflowed`, that
is this.

> ℹ️ **Nano `printf` caveat:** the nano formatter has reduced support for some
> conversions (e.g. `%ll`, full floating-point width/precision). The firmware's
> log lines are fine with it, but keep it in mind if you add new `printf`-style
> formatting.

> ⚠️ **Why the platform is pinned to `espressif32@6.9.0`.**
> [`platformio.ini`](platformio.ini) pins `platform = espressif32@6.9.0`
> (ESP-IDF 5.3) **on purpose — do not let it float to the latest version.**
> The newer `espressif32 @ 7.0.0` pulls in `framework-espidf 6.0.0`, whose
> bundled **`mqtt` (esp-mqtt) and `json` (cJSON) components ship without their
> sources**: the `mqtt` folder contains no `CMakeLists.txt` and the `json`
> component is absent entirely. Because [`src/CMakeLists.txt`](src/CMakeLists.txt)
> requires both — `mqtt` for `mqtt_client.h` and `json` for `cJSON.h` — the
> build aborts at the CMake configuration stage with *"Failed to resolve
> component 'mqtt'"*, before a single source file is compiled. Reinstalling the
> framework does **not** fix it; the published 6.0.0 package itself is
> incomplete. `6.9.0` bundles both components correctly, so the project builds
> with no source changes. Revisit the pin only once a later `espressif32`
> release is confirmed to bundle `mqtt` and `json` properly.

---

## How GNSS is driven (reference)

The SIM7000G exposes its GNSS engine over the same UART used for AT commands:

| AT command | Used by | Purpose |
|------------|---------|---------|
| `AT` / `ATE0` | `Sim7000Modem` | Liveness check / disable echo |
| `AT+CPOWD=1` | `Sim7000Modem::powerOff` | Graceful full power-down |
| `AT+CGNSPWR=1/0` | `enableGnss` / `disableGnss` | GNSS engine power |
| `AT+CGNSMOD=1,g,b,a` | `setConstellations` | Enable GLONASS/BeiDou/Galileo |
| `AT+CGNSINF` | `readFix` | One-shot position/speed/time line — called once per acquisition poll, then once per averaging sample |
| `AT+CGNSTST=1/0` | `readSatelliteCounts` | Stream NMEA (for per-system counts) |

First fix outdoors from cold can take **30 s – several minutes**; until then
`fix.hasFix()` is `false`. Make sure the GNSS antenna is connected and has a
clear view of the sky.

---

## Troubleshooting: "Modem did not respond after power-on"

`Sim7000Modem::powerOn()` logs this when no AT command was answered, which ends
the run (`GNSS init failed … Halting.`). It means **no `OK` came back over the
UART** — which is not the same as "the modem stayed off". The start-up sequence
is built to rule out the software-side causes on its own:

1. **Probe before pulsing.** The modem keeps its power state across an ESP32
   reset, so after a re-flash it is often *already on*. PWRKEY is a toggle, so
   pulsing a running modem would switch it **off**. `powerOn()` therefore probes
   first and only pulses if the modem is genuinely silent. The probe retries
   `AT` several times (`isResponsive(int)`), because a modem that is up but
   still emitting boot URCs (`RDY`, `+CPIN: READY`) will miss the first one.
2. **Baud-rate hunt.** `detectBaudRate()` tries `kModemBaudRate` and then each
   of `kModemBaudCandidates`, two `AT`s per rate (an autobaud modem spends the
   first one measuring the bit timing). The rate that answered is logged. This
   matters because SIM7000G firmware ships at 115200 as often as at 9600, and a
   wrong rate looks identical to a dead modem.
3. **Patience after the pulse.** The poll runs for 30 × 1 s, re-probing every
   candidate rate each second, and logs each failed attempt. The datasheet
   quotes ~4.5 s to a usable UART, but a cold module on a sagging supply is
   slower.

If it still fails, the cause is on the hardware side — the error log repeats
this checklist:

| Check | What to do |
|-------|------------|
| **Supply** | The SIM7000G draws **~2 A peaks**. USB alone frequently cannot boot it. Attach a charged LiPo to the JST connector — this is the most common cause. |
| **PWRKEY polarity** | Most boards idle HIGH and pulse LOW. Some revisions invert this through a transistor: set `kModemPwrKeyActiveLow = false` in `Config.h`. |
| **TX/RX** | `kModemTxPin` / `kModemRxPin` (`27` / `26`) are the T-SIM7000G factory pins; swapped wiring gives exactly this silence. |

> **Big external / protected packs and heat.** A protected Li-ion pack (one with
> a BMS / "load balancer") disconnects its own output on over-temperature,
> over-current or over-discharge, and many stay latched until a **charger voltage
> resets the protection FET** — so a device that "won't boot until you plug in the
> charger" after a hot day (a 60 °C+ car is beyond Li-ion's safe range) is the
> pack protecting itself, not a firmware fault, and `battery_pct` can read high at
> the moment it cuts off. There is no software low-battery shutdown in this
> firmware. Soften the ~2 A transmit sag with a bulk capacitor (1000–4700 µF)
> across VBAT, short/thick leads, and a BMS rated for the peak current.

A *garbled* log (stray bytes rather than silence) points at the baud rate; total
silence points at power or PWRKEY.

> **If the device restarted rather than never started**, read
> [`boot.log`](#boot-log) off the card first — a run of `reset=BROWNOUT` lines
> says the supply is sagging (the same ~2 A peaks as above), while
> `reset=POWERON` with `(RTC CLEARED)` says the rail went away entirely, which is
> a pack or a connector, not the modem.

---

## Troubleshooting: satellites in view, but never a fix

The engine runs, the report lists 20+ satellites in view, `Sats used` stays at
**0**, all DOP values stay at **0.0**, and `waitForFix` eventually gives up.

This is almost always an **RF problem, not a slow cold start**, and the "in
view" count is what misleads: it comes from the almanac and is reported with no
antenna attached at all. Check the **tracked** column and **Strongest signal**
in the satellite report (see [Debug output](#debug-output)) — those measure
actual received signal.

A real cold start looks different: tracked climbs 0 → 1 → 4 over a minute or
two, and the DOP values become non-zero *before* the fix appears. Flat zeros for
minutes mean nothing is being received.

| Symptom in the report | Cause | Fix |
|---|---|---|
| `tracked: 0`, `Strongest signal: 0 dB-Hz` | No RF reaching the receiver | See the three checks below |
| `tracked: 1-3`, signal `< 25 dB-Hz` | Indoors / obstructed. The ephemeris needs ~30 s of *continuous* clean signal to decode, so this never resolves | Move to open sky |
| `tracked: 4+`, signal `35+`, still no fix | Genuinely unusual | Check `AT+CGNSMOD` constellation settings |

When there is no signal at all, in order of likelihood:

1. **Wrong u.FL socket.** The T-SIM7000G has two, and ships with two
   similar-looking antennas. The GNSS antenna belongs in the socket nearest the
   SIM7000G module (marked `GPS`), *not* the LTE one.
2. **Wrong antenna type.** The GNSS antenna is the small square ceramic patch on
   a cable — an **active** antenna. The LTE whip will not work.
3. **Antenna power.** The active antenna's amplifier is fed from the modem's own
   GPIO4 via `AT+SGPIO=0,4,1,1`. `enableGnss()` checks this command's result and
   logs a warning if the modem rejected it, which some firmware builds do.

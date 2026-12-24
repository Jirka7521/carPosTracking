#pragma once

// =============================================================================
//  BluetoothStack  -  The Bluetooth radio, up only while it is needed.
// -----------------------------------------------------------------------------
//  Responsibility (single!): bring the controller and Bluedroid up and down, offer
//  the handful of radio operations a search and a pairing need, and turn every
//  Bluedroid callback into a BluetoothEvent in one queue. It decides nothing.
//
//  Up only while needed, because the stack takes over 100 kB of RAM and shares the
//  one antenna with WiFi. This tracker is never discoverable and never accepts a
//  connection: it always reaches out itself, so there is nothing to attack while
//  the radio is off and little while it is on.
//
//  TWO MODES. up(Mode::Pairing) may agree on new keys. up(Mode::Searching) refuses
//  to: a device that has lost its key - or never had it - must fail rather than be
//  quietly paired anew, which Bluedroid would otherwise do on its own whenever no
//  code has to be compared.
//
//  Two calls reach below the public API, because it has no equivalent (see the
//  .cpp): a real "bond" request - a key agreed without one is thrown away by the
//  phone - and the switch that forbids pairing. Both are part of the pinned IDF.
//
//  Threads: up(), down() and every radio operation are for the ONE worker task that
//  runs the current job; post() may be called from any task. Bluedroid's callbacks
//  carry no context pointer, hence the single static instance.
// =============================================================================

#include <atomic>
#include <cstdint>
#include <vector>

#include "bluetooth/BleBond.h"
#include "bluetooth/BluetoothAddress.h"
#include "bluetooth/BluetoothEvent.h"
#include "bluetooth/BluetoothTransport.h"
#include "esp_gap_ble_api.h"
#include "esp_gap_bt_api.h"
#include "esp_gattc_api.h"
#include "esp_l2cap_bt_api.h"
#include "freertos/FreeRTOS.h"
#include "freertos/queue.h"

class BluetoothStack {
 public:
  enum class Mode : uint8_t { Searching, Pairing };

  // `deviceName` is what a phone shows in its list of paired devices; borrowed.
  explicit BluetoothStack(const char* deviceName);

  // Give back the memory reserved for the radio, for a device that will not use it
  // before the next reboot. Never call anything else here afterwards.
  static void releaseMemory();

  // Create the event queue. Once, before anything else.
  bool begin();

  // Start the radio. False when it did not come up; it is then fully down again.
  bool up(Mode mode);

  // Close every link and stop the radio. Safe to call when it is down.
  void down();

  // --- Events ---------------------------------------------------------------

  // Wait up to `timeoutMs` for the next event. False when none came.
  bool next(BluetoothEvent& event, uint32_t timeoutMs);

  // Put an event in the queue, from any task. False when it is full.
  bool post(const BluetoothEvent& event);

  // Drop everything waiting. Before a new job, so that a leftover "cancel" cannot
  // stop it.
  void clearEvents();

  // --- Finding --------------------------------------------------------------

  void startInquiry(uint32_t seconds);  // Classic; ends with InquiryEnded
  void stopInquiry();
  void startScan();                     // BLE; runs until stopScan()
  void stopScan();

  // --- Connecting -----------------------------------------------------------

  // How long one Classic connection attempt keeps calling the device.
  void setPageTimeout(uint32_t ms);

  // Classic: connect and switch encryption on with the stored key. Answers with
  // Encrypted or LinkFailed - or with nothing, so the caller needs a deadline.
  void encryptClassic(const BluetoothAddress& address);

  // Classic: agree on a new key and have both sides keep it.
  void bondClassic(const BluetoothAddress& address);

  // BLE: connect; then encrypt with the stored key, or pair when there is none.
  void connectBle(const BluetoothAddress& address, uint8_t addressType);
  void encryptBle(const BluetoothAddress& address);
  void pairBle(const BluetoothAddress& address);
  void disconnectBle(const BluetoothAddress& address);

  // Answer a CodeShown event.
  void answerCode(BluetoothTransport transport, const BluetoothAddress& address,
                  bool codesMatch);

  // --- Stored keys ----------------------------------------------------------

  std::vector<BluetoothAddress> classicBonds();
  std::vector<BleBond>          bleBonds();
  void removeBond(BluetoothTransport transport, const BluetoothAddress& address);

 private:
  static void onClassicGap(esp_bt_gap_cb_event_t   event,
                           esp_bt_gap_cb_param_t*  param);
  static void onBleGap(esp_gap_ble_cb_event_t event, esp_ble_gap_cb_param_t* param);
  static void onGattClient(esp_gattc_cb_event_t event, esp_gatt_if_t interface,
                           esp_ble_gattc_cb_param_t* param);
  static void onL2cap(esp_bt_l2cap_cb_event_t event,
                      esp_bt_l2cap_cb_param_t* param);

  // Queue an event that names only a device.
  static void report(BluetoothEvent::Type type, BluetoothTransport transport,
                     const uint8_t* address);

  bool startController();
  bool startHost();
  bool waitUntilReady();
  void configureSecurity();

  static BluetoothStack* instance_;

  const char*          deviceName_;
  QueueHandle_t        queue_;
  Mode                 mode_;
  bool                 up_;
  std::atomic<bool>    l2capReady_;
  std::atomic<uint8_t> gattInterface_;  // ESP_GATT_IF_NONE until registered
};

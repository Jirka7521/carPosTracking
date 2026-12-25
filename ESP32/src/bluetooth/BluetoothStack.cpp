#include "bluetooth/BluetoothStack.h"

#include <cstring>

#include "bluetooth/AdvertParser.h"
#include "esp_bt.h"
#include "esp_bt_main.h"
#include "esp_heap_caps.h"
#include "esp_log.h"
#include "esp_timer.h"
#include "freertos/task.h"

static const char* TAG = "BluetoothStack";

// -----------------------------------------------------------------------------
//  Two Bluedroid functions with no public counterpart in ESP-IDF 5.3. Their
//  headers are private to the bt component, so they are declared here with plain
//  types. Both only post a message to Bluedroid's own task, so any task may call
//  them. A changed signature in another IDF would not be caught by the compiler -
//  one more reason why platformio.ini pins the version.
//
//  BTA_DmBond: "dedicated bonding". Asking for encryption alone also makes the two
//  devices agree on a key, but flags it as good for this connection only; a phone
//  then forgets it, and would never be recognised again.
//
//  BTA_DmSetVisibility: discoverable / connectable (0 = no) and, not reachable any
//  other way, whether a new key may be agreed at all and whether only paired
//  devices may connect.
// -----------------------------------------------------------------------------
extern "C" {
void BTA_DmBond(uint8_t* address);
void BTA_DmSetVisibility(uint16_t discoverable, uint16_t connectable,
                         uint8_t pairable, uint8_t pairedOnly);
}

namespace {

constexpr UBaseType_t kQueueLength = 32;

// Sightings are dropped while fewer places than this are free: another advert comes
// within a second, a lost "encrypted" would cost a whole connection attempt.
constexpr UBaseType_t kReservedForResults = 10;

constexpr uint32_t kReadyTimeoutMs = 3000;
constexpr uint32_t kReadyPollMs    = 20;
constexpr uint32_t kDeinitWaitMs   = 200;

// Below this much free internal RAM the controller cannot start and WiFi would
// starve beside it. An estimate, not a measurement: the log line in up() prints what
// is really left. Without PSRAM this check is what keeps the tracker alive.
constexpr size_t kMinFreeInternalRam = 60 * 1024;

// A dynamic service number no device offers. Reaching for it makes the stack
// authenticate and encrypt first; the refusal that follows is of no interest.
constexpr uint16_t kProbePsm = 0x1001;

// Longest key Bluetooth knows. Insisting on it stops an attacker from talking both
// sides down to a key short enough to guess.
constexpr uint8_t kFullKeySize = 16;

// BLE scan: listen 50 ms of every 100 ms, so WiFi keeps half of the antenna.
constexpr uint16_t kScanIntervalUnits = 160;  // x 0.625 ms
constexpr uint16_t kScanWindowUnits   = 80;

constexpr uint16_t kGattAppId = 0;

uint8_t* raw(const BluetoothAddress& address) {
  // Bluedroid's API takes non-const pointers but only reads through them.
  return const_cast<uint8_t*>(address.bytes);
}

bool check(esp_err_t err, const char* what) {
  if (err != ESP_OK) {
    ESP_LOGE(TAG, "%s failed: %s", what, esp_err_to_name(err));
    return false;
  }
  return true;
}

}  // namespace

BluetoothStack* BluetoothStack::instance_ = nullptr;

BluetoothStack::BluetoothStack(const char* deviceName)
    : deviceName_(deviceName),
      queue_(nullptr),
      mode_(Mode::Searching),
      up_(false),
      l2capReady_(false),
      gattInterface_(ESP_GATT_IF_NONE) {}

void BluetoothStack::releaseMemory() {
  check(esp_bt_mem_release(ESP_BT_MODE_BTDM), "memory release");
}

bool BluetoothStack::begin() {
  instance_ = this;
  if (queue_ == nullptr) {
    queue_ = xQueueCreate(kQueueLength, sizeof(BluetoothEvent));
  }
  return queue_ != nullptr;
}

// ---- Up and down ------------------------------------------------------------

bool BluetoothStack::up(Mode mode) {
  if (up_) {
    return mode_ == mode;
  }

  const size_t freeRam = heap_caps_get_free_size(MALLOC_CAP_INTERNAL);
  if (freeRam < kMinFreeInternalRam) {
    ESP_LOGE(TAG, "only %u bytes of internal RAM free - radio not started.",
             (unsigned)freeRam);
    return false;
  }

  mode_          = mode;
  l2capReady_    = false;
  gattInterface_ = ESP_GATT_IF_NONE;
  up_            = true;  // from here on down() has something to undo

  // The last step hands L2CAP its file descriptors. Without it every classic connect
  // fails inside this chip, unheard, and a search reports "nobody here". Only possible
  // once L2CAP is ready; its deinit in down() undoes it.
  if (!startController() || !startHost() || !waitUntilReady() ||
      !check(esp_bt_l2cap_vfs_register(), "l2cap vfs")) {
    down();
    return false;
  }

  configureSecurity();
  ESP_LOGI(TAG, "radio up (%u bytes of internal RAM free).",
           (unsigned)heap_caps_get_free_size(MALLOC_CAP_INTERNAL));
  return true;
}

bool BluetoothStack::startController() {
  esp_bt_controller_config_t config = BT_CONTROLLER_INIT_CONFIG_DEFAULT();
  return check(esp_bt_controller_init(&config), "controller init") &&
         check(esp_bt_controller_enable(ESP_BT_MODE_BTDM), "controller enable");
}

bool BluetoothStack::startHost() {
  esp_bluedroid_config_t config = BT_BLUEDROID_INIT_CONFIG_DEFAULT();
  return check(esp_bluedroid_init_with_cfg(&config), "host init") &&
         check(esp_bluedroid_enable(), "host enable") &&
         check(esp_bt_gap_register_callback(onClassicGap), "gap callback") &&
         check(esp_ble_gap_register_callback(onBleGap), "ble gap callback") &&
         check(esp_ble_gattc_register_callback(onGattClient),
               "gatt callback") &&
         check(esp_ble_gattc_app_register(kGattAppId), "gatt client") &&
         check(esp_bt_l2cap_register_callback(onL2cap), "l2cap callback") &&
         check(esp_bt_l2cap_init(), "l2cap init");
}

bool BluetoothStack::waitUntilReady() {
  const int64_t deadlineUs =
      esp_timer_get_time() + static_cast<int64_t>(kReadyTimeoutMs) * 1000;
  while (!l2capReady_ || gattInterface_ == ESP_GATT_IF_NONE) {
    if (esp_timer_get_time() > deadlineUs) {
      ESP_LOGE(TAG, "the stack did not become ready.");
      return false;
    }
    vTaskDelay(pdMS_TO_TICKS(kReadyPollMs));
  }
  return true;
}

void BluetoothStack::configureSecurity() {
  esp_bt_gap_set_device_name(deviceName_);

  // First of all, and before any connection: may keys be agreed at all?
  const bool pairing = mode_ == Mode::Pairing;
  BTA_DmSetVisibility(0, 0, pairing ? 1 : 0, pairing ? 0 : 1);
  esp_bt_gap_set_min_enc_key_size(kFullKeySize);

  // "Can show a number and take yes or no": the dashboard is this tracker's
  // screen. That is what makes both sides compare a code.
  esp_bt_io_cap_t classicIo = ESP_BT_IO_CAP_IO;
  esp_bt_gap_set_security_param(ESP_BT_SP_IOCAP_MODE, &classicIo,
                                sizeof(classicIo));

  esp_ble_auth_req_t auth = ESP_LE_AUTH_REQ_SC_MITM_BOND;
  esp_ble_io_cap_t   io   = ESP_IO_CAP_IO;
  uint8_t            size = kFullKeySize;
  uint8_t            keys = ESP_BLE_ENC_KEY_MASK | ESP_BLE_ID_KEY_MASK;
  esp_ble_gap_set_security_param(ESP_BLE_SM_AUTHEN_REQ_MODE, &auth, sizeof(auth));
  esp_ble_gap_set_security_param(ESP_BLE_SM_IOCAP_MODE, &io, sizeof(io));
  esp_ble_gap_set_security_param(ESP_BLE_SM_MAX_KEY_SIZE, &size, sizeof(size));
  esp_ble_gap_set_security_param(ESP_BLE_SM_SET_INIT_KEY, &keys, sizeof(keys));
  esp_ble_gap_set_security_param(ESP_BLE_SM_SET_RSP_KEY, &keys, sizeof(keys));

  esp_ble_scan_params_t scan = {};
  scan.scan_type          = BLE_SCAN_TYPE_ACTIVE;
  scan.own_addr_type      = BLE_ADDR_TYPE_PUBLIC;
  scan.scan_filter_policy = BLE_SCAN_FILTER_ALLOW_ALL;
  scan.scan_interval      = kScanIntervalUnits;
  scan.scan_window        = kScanWindowUnits;
  scan.scan_duplicate     = BLE_SCAN_DUPLICATE_ENABLE;
  esp_ble_gap_set_scan_params(&scan);
}

void BluetoothStack::down() {
  if (!up_) {
    return;
  }

  // Each step tolerates the one before never having happened: this is also the way
  // out of a start that failed half way.
  if (esp_bluedroid_get_status() == ESP_BLUEDROID_STATUS_ENABLED) {
    if (l2capReady_) {
      esp_bt_l2cap_deinit();
      vTaskDelay(pdMS_TO_TICKS(kDeinitWaitMs));
    }
    esp_bluedroid_disable();
  }
  if (esp_bluedroid_get_status() == ESP_BLUEDROID_STATUS_INITIALIZED) {
    esp_bluedroid_deinit();
  }
  if (esp_bt_controller_get_status() == ESP_BT_CONTROLLER_STATUS_ENABLED) {
    esp_bt_controller_disable();
  }
  if (esp_bt_controller_get_status() == ESP_BT_CONTROLLER_STATUS_INITED) {
    esp_bt_controller_deinit();
  }

  up_            = false;
  l2capReady_    = false;
  gattInterface_ = ESP_GATT_IF_NONE;
  ESP_LOGI(TAG, "radio down.");
}

// ---- Events -----------------------------------------------------------------

bool BluetoothStack::next(BluetoothEvent& event, uint32_t timeoutMs) {
  return xQueueReceive(queue_, &event, pdMS_TO_TICKS(timeoutMs)) == pdTRUE;
}

bool BluetoothStack::post(const BluetoothEvent& event) {
  if (event.type == BluetoothEvent::Type::Seen &&
      uxQueueSpacesAvailable(queue_) < kReservedForResults) {
    return false;
  }
  return xQueueSend(queue_, &event, 0) == pdTRUE;
}

void BluetoothStack::clearEvents() { xQueueReset(queue_); }

void BluetoothStack::report(BluetoothEvent::Type type,
                            BluetoothTransport transport,
                            const uint8_t* address) {
  BluetoothEvent event;
  event.type      = type;
  event.transport = transport;
  event.address   = BluetoothAddress::from(address);
  instance_->post(event);
}

// ---- Finding ----------------------------------------------------------------

void BluetoothStack::startInquiry(uint32_t seconds) {
  // The length is counted in steps of 1.28 s.
  const uint32_t steps = (seconds * 100 + 127) / 128;
  check(esp_bt_gap_start_discovery(ESP_BT_INQ_MODE_GENERAL_INQUIRY,
                                   static_cast<uint8_t>(steps), 0),
        "inquiry");
}

void BluetoothStack::stopInquiry() { esp_bt_gap_cancel_discovery(); }

void BluetoothStack::startScan() {
  check(esp_ble_gap_start_scanning(0), "ble scan");  // 0 = until stopped
}

void BluetoothStack::stopScan() { esp_ble_gap_stop_scanning(); }

// ---- Connecting -------------------------------------------------------------

void BluetoothStack::setPageTimeout(uint32_t ms) {
  // Counted in slots of 0.625 ms.
  esp_bt_gap_set_page_timeout(static_cast<uint16_t>(ms * 8 / 5));
}

void BluetoothStack::encryptClassic(const BluetoothAddress& address) {
  check(esp_bt_l2cap_connect(
            ESP_BT_L2CAP_SEC_AUTHENTICATE | ESP_BT_L2CAP_SEC_ENCRYPT, kProbePsm,
            raw(address)),
        "classic connect");
}

void BluetoothStack::bondClassic(const BluetoothAddress& address) {
  BTA_DmBond(raw(address));
}

void BluetoothStack::connectBle(const BluetoothAddress& address,
                                uint8_t                 addressType) {
  check(esp_ble_gattc_open(gattInterface_, raw(address),
                           static_cast<esp_ble_addr_type_t>(addressType),
                           /*is_direct=*/true),
        "ble connect");
}

void BluetoothStack::encryptBle(const BluetoothAddress& address) {
  check(esp_ble_set_encryption(raw(address), ESP_BLE_SEC_ENCRYPT),
        "ble encryption");
}

void BluetoothStack::pairBle(const BluetoothAddress& address) {
  check(esp_ble_set_encryption(raw(address), ESP_BLE_SEC_ENCRYPT_MITM),
        "ble pairing");
}

void BluetoothStack::disconnectBle(const BluetoothAddress& address) {
  esp_ble_gap_disconnect(raw(address));
}

void BluetoothStack::answerCode(BluetoothTransport      transport,
                                const BluetoothAddress& address,
                                bool                    codesMatch) {
  if (transport == BluetoothTransport::Classic) {
    esp_bt_gap_ssp_confirm_reply(raw(address), codesMatch);
  } else {
    esp_ble_confirm_reply(raw(address), codesMatch);
  }
}

// ---- Stored keys ------------------------------------------------------------

std::vector<BluetoothAddress> BluetoothStack::classicBonds() {
  std::vector<BluetoothAddress> bonds;
  int count = esp_bt_gap_get_bond_device_num();
  if (count > 0) {
    // One contiguous array of six-byte addresses, which is what the call fills.
    static_assert(sizeof(BluetoothAddress) == sizeof(esp_bd_addr_t),
                  "an address is exactly its six bytes");
    bonds.resize(count);
    if (esp_bt_gap_get_bond_device_list(
            &count, reinterpret_cast<esp_bd_addr_t*>(bonds.data())) != ESP_OK) {
      count = 0;
    }
    bonds.resize(count);
  }
  return bonds;
}

std::vector<BleBond> BluetoothStack::bleBonds() {
  std::vector<BleBond> bonds;
  int count = esp_ble_get_bond_device_num();
  if (count <= 0) {
    return bonds;
  }
  std::vector<esp_ble_bond_dev_t> stored(count);
  if (esp_ble_get_bond_device_list(&count, stored.data()) != ESP_OK) {
    return bonds;
  }
  for (int i = 0; i < count; ++i) {
    const esp_ble_bond_key_info_t& keys = stored[i].bond_key;
    BleBond bond;
    bond.address = BluetoothAddress::from(stored[i].bd_addr);
    if (keys.key_mask & ESP_LE_KEY_PID) {
      bond.hasIdentity = true;
      bond.identity    = BluetoothAddress::from(keys.pid_key.static_addr);
      memcpy(bond.identityKey, keys.pid_key.irk, BleBond::kKeySize);
    }
    if (keys.key_mask & ESP_LE_KEY_PENC) {
      bond.hasLinkKey = true;
      memcpy(bond.linkKey, keys.penc_key.ltk, BleBond::kKeySize);
    }
    bonds.push_back(bond);
  }
  return bonds;
}

void BluetoothStack::removeBond(BluetoothTransport      transport,
                                const BluetoothAddress& address) {
  if (transport == BluetoothTransport::Classic) {
    esp_bt_gap_remove_bond_device(raw(address));
  } else {
    esp_ble_remove_bond_device(raw(address));
  }
}

// ---- Bluedroid callbacks (on its task) --------------------------------------

void BluetoothStack::onClassicGap(esp_bt_gap_cb_event_t  event,
                                  esp_bt_gap_cb_param_t* param) {
  using Type = BluetoothEvent::Type;
  constexpr BluetoothTransport kClassic = BluetoothTransport::Classic;

  switch (event) {
    case ESP_BT_GAP_DISC_RES_EVT: {
      BluetoothEvent seen;
      seen.type      = Type::Seen;
      seen.transport = kClassic;
      seen.address   = BluetoothAddress::from(param->disc_res.bda);
      for (int i = 0; i < param->disc_res.num_prop; ++i) {
        const esp_bt_gap_dev_prop_t& prop = param->disc_res.prop[i];
        const uint8_t* value = static_cast<const uint8_t*>(prop.val);
        switch (prop.type) {
          case ESP_BT_GAP_DEV_PROP_EIR:
            AdvertParser::parse(value, prop.len, seen);
            break;
          case ESP_BT_GAP_DEV_PROP_BDNAME:
            AdvertParser::copyName(value, prop.len, seen);
            break;
          case ESP_BT_GAP_DEV_PROP_COD: {
            uint32_t classOfDevice = 0;
            memcpy(&classOfDevice, value, sizeof(classOfDevice));
            seen.category = AdvertParser::fromClassOfDevice(classOfDevice);
            break;
          }
          case ESP_BT_GAP_DEV_PROP_RSSI:
            seen.rssi = static_cast<int8_t>(*value);
            break;
          default:
            break;
        }
      }
      instance_->post(seen);
      break;
    }

    case ESP_BT_GAP_DISC_STATE_CHANGED_EVT:
      if (param->disc_st_chg.state == ESP_BT_GAP_DISCOVERY_STOPPED) {
        const BluetoothAddress nobody;
        report(Type::InquiryEnded, kClassic, nobody.bytes);
      }
      break;

    case ESP_BT_GAP_AUTH_CMPL_EVT:
      // Success is reported here only for a key that has just been agreed; using a
      // stored one is silent until the link is encrypted.
      if (param->auth_cmpl.stat == ESP_BT_STATUS_SUCCESS) {
        BluetoothEvent key;
        key.type      = Type::NewKey;
        key.transport = kClassic;
        key.address   = BluetoothAddress::from(param->auth_cmpl.bda);
        key.secure =
            param->auth_cmpl.lk_type == ESP_BT_LINK_KEY_AUTHED_COMB_P192 ||
            param->auth_cmpl.lk_type == ESP_BT_LINK_KEY_AUTHED_COMB_P256;
        instance_->post(key);
      } else {
        report(Type::LinkFailed, kClassic, param->auth_cmpl.bda);
      }
      break;

    case ESP_BT_GAP_ENC_CHG_EVT:
      if (param->enc_chg.enc_mode != ESP_BT_ENC_MODE_OFF) {
        report(Type::Encrypted, kClassic, param->enc_chg.bda);
      }
      break;

    case ESP_BT_GAP_CFM_REQ_EVT: {
      BluetoothEvent code;
      code.type      = Type::CodeShown;
      code.transport = kClassic;
      code.address   = BluetoothAddress::from(param->cfm_req.bda);
      code.code      = param->cfm_req.num_val;
      instance_->post(code);
      break;
    }

    case ESP_BT_GAP_PIN_REQ_EVT: {
      esp_bt_pin_code_t none = {};
      esp_bt_gap_pin_reply(param->pin_req.bda, false, 0, none);
      report(Type::CodeNotPossible, kClassic, param->pin_req.bda);
      break;
    }

    case ESP_BT_GAP_KEY_NOTIF_EVT:
      report(Type::CodeNotPossible, kClassic, param->key_notif.bda);
      break;

    case ESP_BT_GAP_KEY_REQ_EVT:
      esp_bt_gap_ssp_passkey_reply(param->key_req.bda, false, 0);
      report(Type::CodeNotPossible, kClassic, param->key_req.bda);
      break;

    case ESP_BT_GAP_ACL_CONN_CMPL_STAT_EVT:
      if (param->acl_conn_cmpl_stat.stat != ESP_BT_STATUS_SUCCESS) {
        report(Type::LinkFailed, kClassic, param->acl_conn_cmpl_stat.bda);
      }
      break;

    case ESP_BT_GAP_ACL_DISCONN_CMPL_STAT_EVT:
      report(Type::LinkFailed, kClassic, param->acl_disconn_cmpl_stat.bda);
      break;

    default:
      break;
  }
}

void BluetoothStack::onBleGap(esp_gap_ble_cb_event_t  event,
                              esp_ble_gap_cb_param_t* param) {
  using Type = BluetoothEvent::Type;
  constexpr BluetoothTransport kBle = BluetoothTransport::Ble;

  switch (event) {
    case ESP_GAP_BLE_SCAN_RESULT_EVT: {
      if (param->scan_rst.search_evt != ESP_GAP_SEARCH_INQ_RES_EVT) {
        break;
      }
      BluetoothEvent seen;
      seen.type        = Type::Seen;
      seen.transport   = kBle;
      seen.address     = BluetoothAddress::from(param->scan_rst.bda);
      seen.addressType = static_cast<uint8_t>(param->scan_rst.ble_addr_type);
      seen.rssi        = static_cast<int8_t>(param->scan_rst.rssi);
      AdvertParser::parse(
          param->scan_rst.ble_adv,
          param->scan_rst.adv_data_len + param->scan_rst.scan_rsp_len, seen);
      instance_->post(seen);
      break;
    }

    case ESP_GAP_BLE_SEC_REQ_EVT:
      // Only asked when no stored key will do, i.e. it would mean pairing.
      esp_ble_gap_security_rsp(param->ble_security.ble_req.bd_addr,
                               instance_->mode_ == Mode::Pairing);
      break;

    case ESP_GAP_BLE_NC_REQ_EVT: {
      BluetoothEvent code;
      code.type      = Type::CodeShown;
      code.transport = kBle;
      code.address =
          BluetoothAddress::from(param->ble_security.key_notif.bd_addr);
      code.code = param->ble_security.key_notif.passkey;
      instance_->post(code);
      break;
    }

    case ESP_GAP_BLE_PASSKEY_NOTIF_EVT:
      report(Type::CodeNotPossible, kBle,
             param->ble_security.key_notif.bd_addr);
      break;

    case ESP_GAP_BLE_PASSKEY_REQ_EVT:
      esp_ble_passkey_reply(param->ble_security.ble_req.bd_addr, false, 0);
      report(Type::CodeNotPossible, kBle, param->ble_security.ble_req.bd_addr);
      break;

    case ESP_GAP_BLE_KEY_EVT:
      report(Type::NewKey, kBle, param->ble_security.ble_key.bd_addr);
      break;

    case ESP_GAP_BLE_AUTH_CMPL_EVT:
      report(param->ble_security.auth_cmpl.success ? Type::Encrypted
                                                   : Type::LinkFailed,
             kBle, param->ble_security.auth_cmpl.bd_addr);
      break;

    default:
      break;
  }
}

void BluetoothStack::onGattClient(esp_gattc_cb_event_t      event,
                                  esp_gatt_if_t             interface,
                                  esp_ble_gattc_cb_param_t* param) {
  using Type = BluetoothEvent::Type;

  switch (event) {
    case ESP_GATTC_REG_EVT:
      if (param->reg.status == ESP_GATT_OK) {
        instance_->gattInterface_ = interface;
      }
      break;
    case ESP_GATTC_OPEN_EVT:
      report(param->open.status == ESP_GATT_OK ? Type::Connected
                                               : Type::LinkFailed,
             BluetoothTransport::Ble, param->open.remote_bda);
      break;
    case ESP_GATTC_DISCONNECT_EVT:
      report(Type::LinkFailed, BluetoothTransport::Ble,
             param->disconnect.remote_bda);
      break;
    default:
      break;
  }
}

void BluetoothStack::onL2cap(esp_bt_l2cap_cb_event_t  event,
                             esp_bt_l2cap_cb_param_t* param) {
  if (event == ESP_BT_L2CAP_INIT_EVT &&
      param->init.status == ESP_BT_L2CAP_SUCCESS) {
    instance_->l2capReady_ = true;
  }
}

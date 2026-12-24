#include "bluetooth/PresenceSearch.h"

#include <algorithm>
#include <cstring>

#include "esp_log.h"
#include "esp_timer.h"

static const char* TAG = "PresenceSearch";

namespace {

constexpr int64_t kUsPerMs = 1000;

// A phone looks for callers every 1.28 s, a sleepy one every 2.56 s. Calling for
// less than that can miss a device lying next to the antenna.
constexpr uint32_t kMinPageTimeoutMs = 2560;
constexpr uint32_t kMaxPageTimeoutMs = 5120;

// From "the device answered" to "the link is encrypted", on a busy antenna.
constexpr uint32_t kSecureTimeoutMs = 4000;

// Tags advertise every one or two seconds to spare their battery.
constexpr uint32_t kListenMs = 4000;

// Must be longer than CONFIG_BT_BLE_ESTAB_LINK_CONN_TOUT (sdkconfig.defaults), so
// that Bluedroid has given up by itself before the next attempt starts.
constexpr uint32_t kBleConnectTimeoutMs    = 6000;
constexpr uint32_t kBleDisconnectTimeoutMs = 1500;

// Pause between rounds: leaves the antenna to WiFi for a moment.
constexpr uint32_t kRoundPauseMs = 1000;

int64_t inMs(uint32_t ms) {
  return esp_timer_get_time() + static_cast<int64_t>(ms) * kUsPerMs;
}

}  // namespace

PresenceSearch::PresenceSearch(BluetoothStack& stack, BondVault& vault)
    : stack_(stack), vault_(vault), cancelled_(false) {}

PresenceSearch::Outcome PresenceSearch::run(
    const std::vector<KnownDevice>& devices, uint32_t seconds,
    std::vector<std::string>& found) {
  found.clear();
  targets_.clear();
  cancelled_ = false;
  for (const KnownDevice& device : devices) {
    Target target;
    target.device = device;
    targets_.push_back(target);
  }

  // Undo whatever the last search may have cost Bluedroid - see BondVault. If it
  // fails the keys it still has are better than no search.
  vault_.restore();
  if (!stack_.up(BluetoothStack::Mode::Searching)) {
    stack_.down();
    return Outcome::Failed;
  }
  bonds_ = stack_.bleBonds();

  searchRounds(seconds);

  stack_.down();
  if (cancelled_) {
    return Outcome::Cancelled;
  }
  for (const Target& target : targets_) {
    if (target.status == Status::Present) {
      found.push_back(target.device.reference());
    }
  }
  ESP_LOGI(TAG, "search over: %u of %u known device(s) here.",
           (unsigned)found.size(), (unsigned)targets_.size());
  return Outcome::Completed;
}

void PresenceSearch::searchRounds(uint32_t seconds) {
  const int64_t deadlineUs = inMs(seconds * 1000);

  while (!cancelled_) {
    if (missing(BluetoothTransport::Ble) > 0) {
      listen();
    }

    for (Target& target : targets_) {
      if (cancelled_) {
        return;
      }
      if (target.device.method != KnownDevice::Method::Classic ||
          target.status != Status::Missing) {
        continue;
      }
      // Share out the time that is left, within what a phone needs to answer.
      const int64_t leftMs =
          std::max<int64_t>(0, deadlineUs - esp_timer_get_time()) / kUsPerMs;
      const int64_t shareMs =
          leftMs / static_cast<int64_t>(missing(BluetoothTransport::Classic));
      call(target,
           static_cast<uint32_t>(std::min<int64_t>(
               std::max<int64_t>(shareMs, kMinPageTimeoutMs),
               kMaxPageTimeoutMs)));
    }

    const bool everybodyFound = missing(BluetoothTransport::Ble) == 0 &&
                                missing(BluetoothTransport::Classic) == 0;
    if (everybodyFound || esp_timer_get_time() >= deadlineUs) {
      return;
    }

    BluetoothEvent ignored;
    const int64_t  pauseUs = std::min(inMs(kRoundPauseMs), deadlineUs);
    while (next(ignored, pauseUs)) {
    }
  }
}

void PresenceSearch::listen() {
  struct Sighting {
    Target*          target;
    BluetoothAddress address;
    uint8_t          addressType;
  };
  std::vector<Sighting> heard;

  stack_.startScan();
  const int64_t  untilUs = inMs(kListenMs);
  BluetoothEvent event;
  while (next(event, untilUs)) {
    if (event.type != BluetoothEvent::Type::Seen ||
        event.transport != BluetoothTransport::Ble) {
      continue;
    }
    for (Target& target : targets_) {
      if (target.status != Status::Missing) {
        continue;
      }
      if (target.device.method == KnownDevice::Method::BleAddress) {
        if (target.device.address == event.address) {
          target.status = Status::Present;
        }
      } else if (target.device.method == KnownDevice::Method::BleBonded) {
        const BleBond* bond = bondOf(target.device);
        const bool     already =
            std::any_of(heard.begin(), heard.end(), [&target](const Sighting& s) {
              return s.target == &target;
            });
        if (!already && bond != nullptr && bond->resolves(event.address)) {
          heard.push_back({&target, event.address, event.addressType});
        }
      }
    }
    if (missing(BluetoothTransport::Ble) == heard.size()) {
      break;  // nobody left to listen for
    }
  }
  stack_.stopScan();

  for (const Sighting& sighting : heard) {
    if (cancelled_) {
      return;
    }
    prove(*sighting.target, sighting.address, sighting.addressType);
  }
}

void PresenceSearch::prove(Target& target, const BluetoothAddress& address,
                           uint8_t addressType) {
  const BleBond* before = bondOf(target.device);
  if (before == nullptr || !before->hasLinkKey) {
    return;  // without a stored key, encrypting would mean pairing
  }

  stack_.connectBle(address, addressType);

  const int64_t    connectUs = inMs(kBleConnectTimeoutMs);
  BluetoothEvent   event;
  bool             connected = false;
  BluetoothAddress peer;
  while (!connected && next(event, connectUs)) {
    if (event.transport != BluetoothTransport::Ble) {
      continue;
    }
    if (event.type == BluetoothEvent::Type::Connected) {
      connected = true;
      peer      = event.address;
    } else if (event.type == BluetoothEvent::Type::LinkFailed) {
      return;
    }
  }
  if (!connected) {
    return;
  }

  stack_.encryptBle(peer);
  Answer answer =
      awaitProof(BluetoothTransport::Ble, nullptr, kSecureTimeoutMs);

  // Belt and braces: the key the link used must be the very one we had before.
  if (answer == Answer::Proven) {
    for (const BleBond& after : stack_.bleBonds()) {
      if (after.address == before->address &&
          memcmp(after.linkKey, before->linkKey, BleBond::kKeySize) != 0) {
        answer = Answer::Impostor;
      }
    }
  }
  if (answer == Answer::Proven) {
    target.status = Status::Present;
  } else if (answer == Answer::Impostor) {
    ESP_LOGW(TAG, "a device posing as %s has no valid key.", target.device.ref);
    target.status = Status::Impostor;
  }

  // One link at a time: wait for this one to close before the next is opened.
  stack_.disconnectBle(peer);
  const int64_t closeUs = inMs(kBleDisconnectTimeoutMs);
  while (next(event, closeUs)) {
    if (event.type == BluetoothEvent::Type::LinkFailed &&
        event.transport == BluetoothTransport::Ble) {
      break;
    }
  }
}

void PresenceSearch::call(Target& target, uint32_t pageTimeoutMs) {
  stack_.setPageTimeout(pageTimeoutMs);
  stack_.encryptClassic(target.device.address);

  switch (awaitProof(BluetoothTransport::Classic, &target.device.address,
                     pageTimeoutMs + kSecureTimeoutMs)) {
    case Answer::Proven:
      target.status = Status::Present;
      break;
    case Answer::Impostor:
      ESP_LOGW(TAG, "a device posing as %s has no valid key.",
               target.device.ref);
      target.status = Status::Impostor;
      break;
    case Answer::Nothing:
      break;
  }
}

PresenceSearch::Answer PresenceSearch::awaitProof(
    BluetoothTransport transport, const BluetoothAddress* address,
    uint32_t timeoutMs) {
  const int64_t  deadlineUs = inMs(timeoutMs);
  BluetoothEvent event;
  while (next(event, deadlineUs)) {
    if (event.transport != transport ||
        (address != nullptr && event.address != *address)) {
      continue;
    }
    switch (event.type) {
      case BluetoothEvent::Type::Encrypted:
        return Answer::Proven;
      case BluetoothEvent::Type::CodeShown:
        stack_.answerCode(transport, event.address, false);
        return Answer::Impostor;
      case BluetoothEvent::Type::NewKey:
      case BluetoothEvent::Type::CodeNotPossible:
        return Answer::Impostor;
      case BluetoothEvent::Type::LinkFailed:
        return Answer::Nothing;
      default:
        break;
    }
  }
  return Answer::Nothing;
}

bool PresenceSearch::next(BluetoothEvent& event, int64_t deadlineUs) {
  if (cancelled_) {
    return false;
  }
  const int64_t leftUs = deadlineUs - esp_timer_get_time();
  if (leftUs <= 0 ||
      !stack_.next(event, static_cast<uint32_t>(leftUs / kUsPerMs))) {
    return false;
  }
  if (event.type == BluetoothEvent::Type::Cancel) {
    cancelled_ = true;
    return false;
  }
  return true;
}

std::size_t PresenceSearch::missing(BluetoothTransport transport) const {
  return std::count_if(
      targets_.begin(), targets_.end(), [transport](const Target& target) {
        const bool classic =
            target.device.method == KnownDevice::Method::Classic;
        return target.status == Status::Missing &&
               classic == (transport == BluetoothTransport::Classic);
      });
}

const BleBond* PresenceSearch::bondOf(const KnownDevice& device) const {
  for (const BleBond& bond : bonds_) {
    if (bond.address == device.address) {
      return &bond;
    }
  }
  return nullptr;
}

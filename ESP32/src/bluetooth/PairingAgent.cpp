#include "bluetooth/PairingAgent.h"

#include <algorithm>
#include <cstring>

#include "bluetooth/BleAddressKind.h"
#include "esp_log.h"
#include "esp_timer.h"
#include "freertos/task.h"
#include "util/ScopedLock.h"

static const char* TAG = "PairingAgent";

namespace {

constexpr int64_t kUsPerMs = 1000;

// The two protocols take turns on the one antenna while scanning. A phone is found
// within one Classic turn; a tag advertises every one or two seconds.
constexpr uint32_t kInquirySeconds = 6;
constexpr uint32_t kBleScanMs      = 4000;

// Slack for a discovery to finish asking the last devices for their names.
constexpr uint32_t kInquiryGraceMs = 10000;

// How long the radio may work without a person being involved: calling the device,
// exchanging keys. A phone showing its own "pair?" dialog falls under this too, so
// it is as long as the 30 s Bluetooth itself allows, and a little.
constexpr uint32_t kExchangeTimeoutMs = 40000;

// Left for the phone to store the new key before the radio goes away: hanging up
// mid-way makes some of them drop it.
constexpr uint32_t kSettleMs = 2000;

int64_t inMs(uint32_t ms) {
  return esp_timer_get_time() + static_cast<int64_t>(ms) * kUsPerMs;
}

}  // namespace

PairingAgent::PairingAgent(BluetoothStack& stack, BondVault& vault,
                           uint32_t stepTimeoutMs)
    : stack_(stack),
      vault_(vault),
      stepTimeoutMs_(stepTimeoutMs),
      mutex_(xSemaphoreCreateMutex()),
      failure_(Failure::Other),
      cancelled_(false) {}

PairingReport PairingAgent::report() const {
  ScopedLock lock(mutex_);
  return report_;
}

template <typename Change>
void PairingAgent::update(Change change) {
  ScopedLock lock(mutex_);
  change(report_);
  ++report_.revision;
}

PairingAgent::Step PairingAgent::fail(Failure failure) {
  failure_ = failure;
  return Step::Failed;
}

void PairingAgent::run(const std::string&              session,
                       const std::vector<KnownDevice>& known) {
  known_     = known;
  cancelled_ = false;
  failure_   = Failure::Other;
  update([&session](PairingReport& report) {
    const uint32_t revision = report.revision;
    report          = PairingReport();
    report.revision = revision;
    report.session  = session;
    report.state    = PairingReport::State::Scanning;
  });

  Step             step = Step::Failed;
  PairingCandidate chosen;
  std::string      ref;
  KnownDevice      device;
  Protection       protection = Protection::Copyable;

  vault_.restore();
  if (stack_.up(BluetoothStack::Mode::Pairing)) {
    bonds_ = stack_.bleBonds();
    step   = scan(chosen, ref);
    if (step == Step::Done) {
      step = pair(chosen, ref, device, protection);
    }
    if (step == Step::Done) {
      vTaskDelay(pdMS_TO_TICKS(kSettleMs));
    }
  }
  stack_.down();

  // The new key is safe only once it is in the vault: a pairing that cannot be
  // kept must not be reported as one.
  if (step == Step::Done && protection != Protection::Copyable &&
      !vault_.save()) {
    step = fail(Failure::Other);
  }

  update([&](PairingReport& report) {
    if (step == Step::Done) {
      report.state      = PairingReport::State::Paired;
      report.protection = protection;
      report.device     = device;
    } else if (step == Step::Cancelled) {
      report.state = PairingReport::State::None;
    } else {
      report.state   = PairingReport::State::Failed;
      report.failure = failure_;
    }
  });
  ESP_LOGI(TAG, "pairing session over: %s.",
           step == Step::Done ? "paired"
                              : (step == Step::Cancelled ? "cancelled" : "failed"));
}

// ---- Choosing ---------------------------------------------------------------

PairingAgent::Step PairingAgent::scan(PairingCandidate& chosen,
                                      std::string&      ref) {
  CandidateList list;
  const int64_t deadlineUs = inMs(stepTimeoutMs_);
  bool          classicTurn = true;

  while (esp_timer_get_time() < deadlineUs) {
    int64_t turnUs;
    if (classicTurn) {
      stack_.startInquiry(kInquirySeconds);
      turnUs = inMs(kInquirySeconds * 1000 + kInquiryGraceMs);
    } else {
      stack_.startScan();
      turnUs = inMs(kBleScanMs);
    }

    bool           picked = false;
    BluetoothEvent event;
    while (!picked && next(event, turnUs)) {
      if (event.type == BluetoothEvent::Type::Seen) {
        if (!isKnown(event) && list.note(event)) {
          update([&list](PairingReport& report) {
            report.candidates = list.all();
          });
        }
      } else if (event.type == BluetoothEvent::Type::InquiryEnded &&
                 classicTurn) {
        break;
      } else if (event.type == BluetoothEvent::Type::Select) {
        const PairingCandidate* candidate = list.find(event.number);
        if (candidate != nullptr) {
          chosen = *candidate;
          ref    = event.ref;
          picked = true;
        }
      }
    }

    if (classicTurn) {
      stack_.stopInquiry();
    } else {
      stack_.stopScan();
    }
    if (cancelled_) {
      return Step::Cancelled;
    }
    if (picked) {
      return Step::Done;
    }
    classicTurn = !classicTurn;
  }
  return fail(Failure::Timeout);
}

bool PairingAgent::isKnown(const BluetoothEvent& seen) const {
  return std::any_of(
      known_.begin(), known_.end(), [&seen, this](const KnownDevice& device) {
        if (device.address == seen.address) {
          return true;
        }
        return device.method == KnownDevice::Method::BleBonded &&
               std::any_of(bonds_.begin(), bonds_.end(),
                           [&](const BleBond& bond) {
                             return bond.address == device.address &&
                                    bond.resolves(seen.address);
                           });
      });
}

// ---- Pairing ----------------------------------------------------------------

PairingAgent::Step PairingAgent::pair(const PairingCandidate& chosen,
                                      const std::string&      ref,
                                      KnownDevice&            device,
                                      Protection&             protection) {
  update([&ref](PairingReport& report) {
    report.state = PairingReport::State::Pairing;
    report.ref   = ref;
    report.candidates.clear();
  });

  strlcpy(device.ref, ref.c_str(), sizeof(device.ref));
  device.address = chosen.address;

  if (!chosen.pairable) {
    // Nothing to agree on: its address is all there will ever be.
    device.method = KnownDevice::Method::BleAddress;
    protection    = Protection::Copyable;
    return Step::Done;
  }

  bool codeCompared = false;
  Step step;
  if (chosen.transport == BluetoothTransport::Classic) {
    device.method = KnownDevice::Method::Classic;
    step          = pairClassic(chosen, codeCompared);
  } else {
    device.method = KnownDevice::Method::BleBonded;
    step          = pairBle(chosen, codeCompared, device.address);
  }
  protection = codeCompared ? Protection::Secure : Protection::Weak;
  return step;
}

PairingAgent::Step PairingAgent::pairClassic(const PairingCandidate& chosen,
                                             bool&                   codeCompared) {
  stack_.bondClassic(chosen.address);

  BluetoothEvent last;
  const Step step = follow(BluetoothTransport::Classic,
                           BluetoothEvent::Type::NewKey, codeCompared, last);
  // Both must agree that a code was compared: the person said so, and the key is of
  // the kind that is only made that way.
  codeCompared = codeCompared && last.secure;
  return step;
}

PairingAgent::Step PairingAgent::pairBle(const PairingCandidate& chosen,
                                         bool&                   codeCompared,
                                         BluetoothAddress&       storedAs) {
  stack_.connectBle(chosen.address, chosen.addressType);

  BluetoothEvent last;
  Step step = follow(BluetoothTransport::Ble, BluetoothEvent::Type::Connected,
                     codeCompared, last);
  if (step != Step::Done) {
    return step == Step::Failed ? fail(Failure::NotSupported) : step;
  }
  const BluetoothAddress peer = last.address;

  stack_.pairBle(peer);
  step = follow(BluetoothTransport::Ble, BluetoothEvent::Type::Encrypted,
                codeCompared, last);
  if (step != Step::Done) {
    // A device that hangs up without ever showing a code does not do pairing.
    return step == Step::Failed && !codeCompared &&
                   failure_ == Failure::Rejected
               ? fail(Failure::NotSupported)
               : step;
  }

  // Encrypted is not enough: it must also have left a key, and - if its address
  // keeps changing - the identity key that lets us tell it is the same one.
  for (const BleBond& bond : stack_.bleBonds()) {
    const bool isIt = bond.address == peer || bond.resolves(chosen.address);
    const bool canBeFound =
        bond.hasIdentity || bleAddressKind(chosen.address, chosen.addressType) ==
                                BleAddressKind::Fixed;
    if (isIt && bond.hasLinkKey && canBeFound) {
      storedAs = bond.address;
      return Step::Done;
    }
  }
  return fail(Failure::NotSupported);
}

PairingAgent::Step PairingAgent::follow(BluetoothTransport   transport,
                                        BluetoothEvent::Type wanted,
                                        bool&                codeCompared,
                                        BluetoothEvent&      last) {
  int64_t deadlineUs = inMs(kExchangeTimeoutMs);
  while (next(last, deadlineUs)) {
    if (last.transport != transport) {
      continue;
    }
    if (last.type == wanted) {
      return Step::Done;
    }
    switch (last.type) {
      case BluetoothEvent::Type::CodeShown: {
        const Step step = compareCode(last);
        if (step != Step::Done) {
          return step;
        }
        codeCompared = true;
        deadlineUs   = inMs(kExchangeTimeoutMs);
        break;
      }
      case BluetoothEvent::Type::CodeNotPossible:
        return fail(Failure::NotSupported);
      case BluetoothEvent::Type::LinkFailed:
        return fail(Failure::Rejected);
      default:
        break;
    }
  }
  return cancelled_ ? Step::Cancelled : fail(Failure::Timeout);
}

PairingAgent::Step PairingAgent::compareCode(const BluetoothEvent& shown) {
  update([&shown](PairingReport& report) {
    report.state = PairingReport::State::Code;
    report.code  = shown.code;
  });

  const int64_t  deadlineUs = inMs(stepTimeoutMs_);
  BluetoothEvent event;
  while (next(event, deadlineUs)) {
    if (event.type == BluetoothEvent::Type::Confirm) {
      stack_.answerCode(shown.transport, shown.address, event.accepted);
      if (!event.accepted) {
        return fail(Failure::Rejected);
      }
      update([](PairingReport& report) {
        report.state = PairingReport::State::Pairing;
        report.code  = 0;
      });
      return Step::Done;
    }
    if (event.type == BluetoothEvent::Type::LinkFailed &&
        event.transport == shown.transport) {
      return fail(Failure::Rejected);  // refused, or timed out, on the phone
    }
  }
  stack_.answerCode(shown.transport, shown.address, false);
  return cancelled_ ? Step::Cancelled : fail(Failure::Timeout);
}

bool PairingAgent::next(BluetoothEvent& event, int64_t deadlineUs) {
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

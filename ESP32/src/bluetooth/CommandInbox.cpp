#include "bluetooth/CommandInbox.h"

#include "util/ScopedLock.h"

namespace {

// QoS 1: the broker repeats a command until we have it. A duplicate is refused by
// its sequence number.
constexpr int kSubscribeQos = 1;

// Limits on what an unverified sender can make this device hold in memory: a
// reconnect brings at most one removal per known device and a scan, and one signed
// command is well under a kilobyte.
constexpr std::size_t kMaxMessages     = 32;
constexpr std::size_t kMaxMessageBytes = 1024;

}  // namespace

CommandInbox::CommandInbox(MqttClient& mqtt, const char* topic)
    : mqtt_(mqtt), topic_(topic), mutex_(xSemaphoreCreateMutex()) {}

bool CommandInbox::begin() {
  if (mutex_ == nullptr) {
    return false;
  }
  mqtt_.addMessageHandler(
      [this](const std::string& topic, const std::string& payload) {
        onMessage(topic, payload);
      });
  return mqtt_.subscribe(topic_, kSubscribeQos);
}

void CommandInbox::onMessage(const std::string& topic,
                             const std::string& payload) {
  if (topic != topic_ || payload.size() > kMaxMessageBytes) {
    return;
  }
  ScopedLock lock(mutex_);
  if (messages_.size() < kMaxMessages) {
    messages_.push_back(payload);
  }
}

std::vector<std::string> CommandInbox::takeAll() {
  std::vector<std::string> taken;
  ScopedLock               lock(mutex_);
  taken.swap(messages_);
  return taken;
}

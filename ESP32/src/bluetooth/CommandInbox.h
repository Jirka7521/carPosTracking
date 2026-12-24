#pragma once

// =============================================================================
//  CommandInbox  -  Commands on their way from the MQTT task to the main task.
// -----------------------------------------------------------------------------
//  Responsibility (single!): receive messages on the command topic and hold them,
//  unread, until the main task has time. Checking a signature takes a while and the
//  MQTT task must not be kept waiting - the same split as AckWatcher.
// =============================================================================

#include <string>
#include <vector>

#include "freertos/FreeRTOS.h"
#include "freertos/semphr.h"
#include "mqtt/MqttClient.h"

class CommandInbox {
 public:
  // Both borrowed.
  CommandInbox(MqttClient& mqtt, const char* topic);

  // Subscribe. Before MqttClient::begin().
  bool begin();

  // Everything received since the last call, oldest first.
  std::vector<std::string> takeAll();

 private:
  void onMessage(const std::string& topic, const std::string& payload);

  MqttClient&              mqtt_;
  const char*              topic_;
  SemaphoreHandle_t        mutex_;
  std::vector<std::string> messages_;
};

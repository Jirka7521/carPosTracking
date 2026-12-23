#include "bluetooth/BluetoothWorker.h"

#include <utility>

#include "esp_log.h"
#include "freertos/FreeRTOS.h"
#include "freertos/task.h"

static const char* TAG = "BluetoothWorker";

namespace {

// Enough for NVS access and std::vector work; the heavy lifting happens on
// Bluedroid's own tasks.
constexpr uint32_t kStackBytes = 6144;

// The same as the main task: the job mostly waits.
constexpr UBaseType_t kPriority = 1;

}  // namespace

BluetoothWorker::BluetoothWorker() : busy_(false) {}

bool BluetoothWorker::start(std::function<void()> job) {
  if (busy_) {
    return false;
  }
  job_  = std::move(job);
  busy_ = true;
  if (xTaskCreate(run, "bluetooth", kStackBytes, this, kPriority, nullptr) !=
      pdPASS) {
    ESP_LOGE(TAG, "no memory for the task.");
    busy_ = false;
    return false;
  }
  return true;
}

void BluetoothWorker::run(void* self) {
  BluetoothWorker* worker = static_cast<BluetoothWorker*>(self);
  worker->job_();
  worker->busy_ = false;  // last touch: the main task may start the next job now
  vTaskDelete(nullptr);
}

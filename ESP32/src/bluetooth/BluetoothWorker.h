#pragma once

// =============================================================================
//  BluetoothWorker  -  Runs one radio job at a time, off the main task.
// -----------------------------------------------------------------------------
//  Responsibility (single!): give a search or a pairing, which wait for the radio
//  for up to minutes, a FreeRTOS task of their own - the main loop meanwhile keeps
//  acquiring fixes and publishing. The task exists only while a job runs.
//
//  One job at a time is a property of the radio, not a limitation: a search and a
//  pairing would fight over the same stack.
//
//  Handing results back: a job writes them before it returns, and the main task
//  reads them only once busy() is false. The atomic flag orders the two, so no lock
//  is needed.
// =============================================================================

#include <atomic>
#include <functional>

class BluetoothWorker {
 public:
  BluetoothWorker();

  // Run `job` on a new task. False when one is still running or there is no memory.
  bool start(std::function<void()> job);

  bool busy() const { return busy_; }

 private:
  static void run(void* self);

  std::atomic<bool>     busy_;
  std::function<void()> job_;
};

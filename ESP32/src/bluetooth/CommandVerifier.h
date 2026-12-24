#pragma once

// =============================================================================
//  CommandVerifier  -  Is this command really from the server, and is it new?
// -----------------------------------------------------------------------------
//  Responsibility (single!): turn one message from the command topic into a
//  BluetoothCommand, or refuse it.
//
//  Whoever can add a known device can silence the red alert for good, so the broker
//  - or anybody who breaks into it - must not be able to. TLS does not help there;
//  the signature does. Four checks, all of them needed:
//
//      signature   ECDSA P-256 over the exact payload bytes, made by the server
//      device      a command for another tracker cannot be redirected to this one
//      nonce       drawn anew for every connection, so a recorded command is dead
//                  as soon as the link drops
//      seq         strictly rising, so it is dead within the connection as well
//
//  Format: BluetoothCommandDto / SignedCommandDto in the API.
//
//  Runs on the MAIN task only.
// =============================================================================

#include <string>

#include "bluetooth/BluetoothCommand.h"
#include "mbedtls/pk.h"

class CommandVerifier {
 public:
  // Both borrowed.
  CommandVerifier(const char* publicKeyPem, const char* deviceId);
  ~CommandVerifier();

  CommandVerifier(const CommandVerifier&)            = delete;
  CommandVerifier& operator=(const CommandVerifier&) = delete;

  // Read the public key. False when it is missing or not an elliptic-curve key.
  bool begin();

  // Start over with a fresh nonce; commands made for the old one are refused.
  const std::string& newNonce();

  const std::string& nonce() const { return nonce_; }

  // Check `message` and read it into `command`. False - and logged - when any
  // check fails.
  bool open(const std::string& message, BluetoothCommand& command);

 private:
  bool signatureHolds(const std::string& payload, const std::string& signature);
  bool read(const std::string& payload, BluetoothCommand& command);

  const char*        publicKeyPem_;
  const char*        deviceId_;
  mbedtls_pk_context key_;
  std::string        nonce_;
  double             lastSequence_;
};

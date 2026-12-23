#pragma once

// =============================================================================
//  CommandGreeting  -  What "online" adds for a device that takes commands.
// -----------------------------------------------------------------------------
//  A plain value. The nonce tells the server how to address commands to exactly
//  this connection (see CommandVerifier); the list of known devices lets it close
//  every difference that came up while the two could not talk.
// =============================================================================

#include <string>
#include <vector>

struct CommandGreeting {
  std::string              nonce;
  std::vector<std::string> knownRefs;
};

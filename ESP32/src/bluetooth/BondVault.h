#pragma once

// =============================================================================
//  BondVault  -  A copy of the pairing keys that no failed connection can erase.
// -----------------------------------------------------------------------------
//  Responsibility (single!): protect Bluedroid's stored pairing keys from
//  Bluedroid itself.
//
//  When a device answers "I do not know that key" - which anybody can do who has
//  copied a phone's address - Bluedroid deletes the stored key and offers to pair
//  again. A single passer-by could so make this tracker forget the owner's phone
//  for good. So the keys are copied here right after a pairing (or a removal), and
//  put back before every search if Bluedroid's copy no longer matches.
//
//  Both sides are NVS namespaces and the copy is blob for blob - this class never
//  looks inside. Call it only while the Bluetooth stack is DOWN: Bluedroid reads its
//  store when it starts and would overwrite whatever is put there later.
// =============================================================================

class BondVault {
 public:
  // Make the vault match what Bluedroid has now. After a pairing or a removal.
  bool save();

  // Make Bluedroid's store match the vault. Before the stack starts. Writes only
  // when the two differ, so the usual search costs no flash wear.
  bool restore();

  // Erase the keys from both - no known device is left.
  bool wipe();
};

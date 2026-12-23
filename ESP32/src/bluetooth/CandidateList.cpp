#include "bluetooth/CandidateList.h"

#include "bluetooth/BleAddressKind.h"

bool CandidateList::note(const BluetoothEvent& seen) {
  for (PairingCandidate& known : candidates_) {
    if (known.address != seen.address) {
      continue;
    }

    bool changed = false;
    if (known.transport == BluetoothTransport::Ble &&
        seen.transport == BluetoothTransport::Classic) {
      known.transport = BluetoothTransport::Classic;
      known.pairable  = true;
      changed         = true;
    }
    if (known.name.empty() && seen.name[0] != '\0') {
      known.name = seen.name;
      changed    = true;
    }
    if (known.category == DeviceCategory::Other &&
        seen.category != DeviceCategory::Other) {
      known.category = seen.category;
      changed        = true;
    }
    if (seen.rssi != 0) {
      known.rssi = seen.rssi;
    }
    return changed;
  }

  const std::size_t limit = seen.transport == BluetoothTransport::Classic
                                ? kMaxCandidates
                                : kMaxBleCandidates;
  if (candidates_.size() >= limit || !isWorthOffering(seen)) {
    return false;
  }

  PairingCandidate candidate;
  candidate.number      = static_cast<int>(candidates_.size()) + 1;
  candidate.name        = seen.name;
  candidate.category    = seen.category;
  candidate.rssi        = seen.rssi;
  candidate.transport   = seen.transport;
  candidate.address     = seen.address;
  candidate.addressType = seen.addressType;
  candidate.pairable =
      seen.transport == BluetoothTransport::Classic ||
      bleAddressKind(seen.address, seen.addressType) != BleAddressKind::Fixed;
  candidates_.push_back(candidate);
  return true;
}

const PairingCandidate* CandidateList::find(int number) const {
  for (const PairingCandidate& candidate : candidates_) {
    if (candidate.number == number) {
      return &candidate;
    }
  }
  return nullptr;
}

bool CandidateList::isWorthOffering(const BluetoothEvent& seen) {
  if (seen.transport == BluetoothTransport::Classic) {
    return true;
  }
  switch (bleAddressKind(seen.address, seen.addressType)) {
    case BleAddressKind::Fixed:
    case BleAddressKind::Resolvable:
      return seen.name[0] != '\0' || seen.category != DeviceCategory::Other;
    case BleAddressKind::Anonymous:
    default:
      // Offered only so that the person gets a clear "cannot be added" for a tag
      // they are holding, rather than wondering why it is missing.
      return seen.isTag;
  }
}

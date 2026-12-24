// ============================================================
// shareConditions — the two optional conditions of a temporary share link, as
// its form holds them, and the limits the form checks before sending.
//
// Null means the condition is off. An empty list means it is on but not filled
// in yet, which the form must not send: the server refuses it, because "no
// device chosen" must never come to mean "show everything".
// ============================================================

import type { ShareZonePointDto } from '../services/apiTypes'

// Mirrors ShareLinkRules on the API.
export const SHARE_ZONE_POINTS = { min: 3, max: 50 } as const

export type ShareConditions = {
  bluetoothDeviceIds: string[] | null
  zone: ShareZonePointDto[] | null
}

export const NO_SHARE_CONDITIONS: ShareConditions = { bluetoothDeviceIds: null, zone: null }

// Whether every condition that is on is also filled in. A zone whose outline
// crosses itself passes here; the server is the one that recognises it.
export function areShareConditionsComplete(conditions: ShareConditions): boolean {
  return (conditions.bluetoothDeviceIds === null || conditions.bluetoothDeviceIds.length > 0)
    && (conditions.zone === null || conditions.zone.length >= SHARE_ZONE_POINTS.min)
}

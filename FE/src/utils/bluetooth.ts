// ---------------------------------------------------------------------------
// bluetooth — what the known-device feature's codes MEAN, and the small sums
// behind its pictures: how strong a signal is, and where on a trip's timeline a
// device was seen.
//
// Tables hold translation KEYS, like every label table in utils/. They are
// reached through a constant, so their prefixes are in i18next.config.ts
// preservePatterns — without that, `npm run i18n:extract` would delete them.
// ---------------------------------------------------------------------------

import { formatDayMonth, formatTime } from '../i18n/format'
import type {
  BluetoothCategory,
  BluetoothPairingFailure,
  BluetoothPairingState,
  BluetoothProtection,
  BluetoothSearchTrigger,
  TripBluetoothDto,
  TripBluetoothSpanDto,
  TripSummaryDto,
} from '../services/apiTypes'
import { parseApiTimestamp } from './dates'

// Longest shared name, as the API enforces it (BluetoothRules.MaxNameLength).
export const MAX_BLUETOOTH_NAME_LENGTH: number = 64

// Every category, in the order the picker offers them.
export const BLUETOOTH_CATEGORIES: readonly BluetoothCategory[] = [
  'phone',
  'watch',
  'audio',
  'tag',
  'computer',
  'other',
]

export const CATEGORY_LABEL_KEYS = {
  phone: 'bluetooth:category.phone',
  watch: 'bluetooth:category.watch',
  audio: 'bluetooth:category.audio',
  tag: 'bluetooth:category.tag',
  computer: 'bluetooth:category.computer',
  other: 'bluetooth:category.other',
} as const satisfies Record<BluetoothCategory, string>

// Decorative; always rendered aria-hidden beside the name.
export const CATEGORY_ICONS: Record<BluetoothCategory, string> = {
  phone: '📱',
  watch: '⌚',
  audio: '🎧',
  tag: '🏷️',
  computer: '💻',
  other: '🔵',
}

export const PROTECTION_LABEL_KEYS = {
  secure: 'bluetooth:protection.secure',
  weak: 'bluetooth:protection.weak',
  copyable: 'bluetooth:protection.copyable',
} as const satisfies Record<BluetoothProtection, string>

// The sentence behind the pill: what the word means for the owner.
export const PROTECTION_HINT_KEYS = {
  secure: 'bluetooth:protectionHint.secure',
  weak: 'bluetooth:protectionHint.weak',
  copyable: 'bluetooth:protectionHint.copyable',
} as const satisfies Record<BluetoothProtection, string>

export const SEARCH_TRIGGER_LABEL_KEYS = {
  accelerometer: 'bluetooth:trigger.accelerometer',
  interval: 'bluetooth:trigger.interval',
} as const satisfies Record<BluetoothSearchTrigger, string>

export const PAIRING_FAILURE_KEYS = {
  trackerSilent: 'bluetooth:failure.trackerSilent',
  timeout: 'bluetooth:failure.timeout',
  rejected: 'bluetooth:failure.rejected',
  notSupported: 'bluetooth:failure.notSupported',
  limitReached: 'bluetooth:failure.limitReached',
  error: 'bluetooth:failure.error',
} as const satisfies Record<BluetoothPairingFailure, string>

// Whether a pairing in this state is still going, so worth polling and worth
// offering to continue.
export function isPairingActive(state: BluetoothPairingState): boolean {
  return state === 'waiting' || state === 'scanning' || state === 'pairing' || state === 'confirm'
}

export type SignalStrength = 'strong' | 'medium' | 'weak'

export const SIGNAL_LABEL_KEYS = {
  strong: 'bluetooth:signal.strong',
  medium: 'bluetooth:signal.medium',
  weak: 'bluetooth:signal.weak',
} as const satisfies Record<SignalStrength, string>

// Rough steps, not a distance: metal, pockets and the antenna move the reading by
// more than a few metres do. −60 dBm is typically within arm's reach, below −80
// another car away. Good enough to tell your phone from the neighbour's.
export function signalStrength(dbm: number): SignalStrength {
  if (dbm >= -60) {
    return 'strong'
  }
  return dbm >= -80 ? 'medium' : 'weak'
}

// "14:32" for today, "21/12 14:32" for any other day.
export function formatMoment(value: string): string {
  const parsed: Date | null = parseApiTimestamp(value)
  if (parsed === null) {
    return '—'
  }
  const isToday: boolean = parsed.toDateString() === new Date().toDateString()
  return isToday ? formatTime(parsed) : `${formatDayMonth(parsed)} ${formatTime(parsed)}`
}

// "14:02–14:52", or one time for a device a single search found.
export function describeSpan(span: TripBluetoothSpanDto): string {
  const from: Date | null = parseApiTimestamp(span.from)
  const to: Date | null = parseApiTimestamp(span.to)
  if (from === null || to === null) {
    return '—'
  }
  const fromText: string = formatTime(from)
  const toText: string = formatTime(to)
  return fromText === toText ? fromText : `${fromText}–${toText}`
}

// The stretch of time a trip's presence bars are drawn over.
export type PresenceScale = { start: Date; end: Date }

const MINUTE_MS: number = 60_000

// From the departure to the end. A trip still going has no end yet, and a search
// can be newer than the newest fix, so the last sighting may push it out; the
// minute's floor keeps a trip with one search from dividing by zero.
export function presenceScale(trip: TripSummaryDto, bluetooth: TripBluetoothDto): PresenceScale | null {
  const start: Date | null = parseApiTimestamp(trip.departure ?? trip.startTime)
  if (start === null) {
    return null
  }
  const ends: number[] = bluetooth.devices
    .flatMap((device) => device.spans)
    .map((span) => parseApiTimestamp(span.to)?.getTime() ?? 0)
  if (trip.endTime !== null) {
    ends.push(parseApiTimestamp(trip.endTime)?.getTime() ?? 0)
  }
  return { start, end: new Date(Math.max(start.getTime() + MINUTE_MS, ...ends)) }
}

// Where a span sits on the scale, in percent. A sighting by one search has no
// length; the stylesheet gives it a minimum width so it is still visible.
export function spanPlacement(
  span: TripBluetoothSpanDto,
  scale: PresenceScale,
): { left: number; width: number } {
  const startMs: number = scale.start.getTime()
  const total: number = scale.end.getTime() - startMs
  const from: number = parseApiTimestamp(span.from)?.getTime() ?? startMs
  const to: number = parseApiTimestamp(span.to)?.getTime() ?? from
  const left: number = clampPercent(((from - startMs) / total) * 100)
  const right: number = clampPercent(((to - startMs) / total) * 100)
  return { left, width: Math.max(0, right - left) }
}

function clampPercent(value: number): number {
  return Math.min(100, Math.max(0, value))
}

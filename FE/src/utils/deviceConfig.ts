// ---------------------------------------------------------------------------
// Pure helpers for the remote device-settings panel.
//
// They live here rather than inside the components because the *same* diff has
// to drive three things at once: the sync graphic at the top of the section, the
// pending-change table under it, and the little "device still on 60 s" note
// beside each input. Computing it in one place is what keeps those three from
// ever disagreeing with each other.
//
// Everything here is a pure function of its arguments — no API calls, no state.
// The helpers that produce PROSE read the active language from the i18next
// singleton, which is the one input they do not take as an argument; see the
// note at the top of utils/dates.ts for why it is not passed in.
// ---------------------------------------------------------------------------

import i18n from '../i18n'
import { formatInteger, formatNumber } from '../i18n/format'
import type { DeviceConfigStateDto, DeviceConfigValuesDto } from '../services/apiTypes'

// 'unknown' is deliberately distinct from 'pending'. Pending means we published
// something the device has not acknowledged yet; unknown means it has never told
// us anything, so we cannot say whether it agrees — an important difference when
// you are deciding whether to go and look at the hardware.
export type ConfigSyncState = 'synced' | 'pending' | 'unknown'

export function resolveSyncState(state: DeviceConfigStateDto): ConfigSyncState {
  if (state.applied === null) {
    return 'unknown'
  }
  return state.isInSync ? 'synced' : 'pending'
}

// The bounds the API enforces with a 400 and the firmware clamps to. Repeated
// here (from ESP32/src/config/Config.h via the API's DeviceConfigRules) because
// the number inputs need them as `min`/`max`, and because a client-side check
// gives a better message than a round trip. The server is still the authority.
export const CONFIG_LIMITS = {
  intervalSeconds: { min: 5, max: 86400 },
  fixTimeoutSeconds: { min: 15, max: 3600 },
  queueMaxFixes: { min: 100, max: 100000 },
  retryIntervalHours: { min: 1, max: 720 },
  retryMaxAgeHours: { min: 0, max: 8760 },
  configCheckSeconds: { min: 60, max: 86400 },
  motionThresholdMg: { min: 63, max: 2000 },
  motionSpeedKmph: { min: 1, max: 50 },
  motionWakeWaitSeconds: { min: 30, max: 3600 },
  motionStopWaitSeconds: { min: 60, max: 7200 },
  // The moving set is bounded exactly like the standby set it mirrors.
  movingIntervalSeconds: { min: 5, max: 86400 },
  movingFixTimeoutSeconds: { min: 15, max: 3600 },
  bluetoothIntervalSeconds: { min: 60, max: 86400 },
  bluetoothSearchSeconds: { min: 10, max: 300 },
} as const

// Every editable key, in the order the form and the pending table present them.
// Driving both from one array is what stops a newly added setting from showing
// up in the form but silently missing from the diff.
export const CONFIG_FIELD_ORDER: readonly (keyof DeviceConfigValuesDto)[] = [
  'intervalSeconds',
  'sleepBetween',
  'fixTimeoutSeconds',
  'queueMaxFixes',
  'retryIntervalHours',
  'retryMaxAgeHours',
  'configCheckSeconds',
  'motionEnabled',
  'motionThresholdMg',
  'motionSpeedKmph',
  'motionWakeWaitSeconds',
  'motionStopWaitSeconds',
  'movingIntervalSeconds',
  'movingSleepBetween',
  'movingFixTimeoutSeconds',
  'bluetoothEnabled',
  'bluetoothIntervalSeconds',
  'bluetoothSearchSeconds',
]

// The three settings that differ per operating mode, as a map from the role a
// setting plays to the key that holds it. With motion wake there are two
// copies — standby and moving — and ModeValuesFields renders either one from
// the same JSX by being handed one of these maps. Typing each role as the pair
// of keys it can be stops a caller asking a mode for a setting it does not
// have; it cannot stop a map that mixes the two modes, which is why there are
// only these two and nothing else builds one.
export type ModeKeys = {
  interval: 'intervalSeconds' | 'movingIntervalSeconds'
  sleepBetween: 'sleepBetween' | 'movingSleepBetween'
  fixTimeout: 'fixTimeoutSeconds' | 'movingFixTimeoutSeconds'
}

export const STANDBY_KEYS: ModeKeys = {
  interval: 'intervalSeconds',
  sleepBetween: 'sleepBetween',
  fixTimeout: 'fixTimeoutSeconds',
}

export const MOVING_KEYS: ModeKeys = {
  interval: 'movingIntervalSeconds',
  sleepBetween: 'movingSleepBetween',
  fixTimeout: 'movingFixTimeoutSeconds',
}

// The four settings with ONE value for both modes: the queue cap, the two retry
// knobs and the config re-check. They govern storage and the link rather than
// how the car is sampled, and the firmware applies them whichever mode is in
// force — a queue cap that followed the mode would trim the queue every time
// the car parked. SharedValuesFields renders them, once.
export const SHARED_KEYS = [
  'queueMaxFixes',
  'retryIntervalHours',
  'retryMaxAgeHours',
  'configCheckSeconds',
] as const satisfies readonly (keyof DeviceConfigValuesDto)[]

// Short labels used wherever a setting is named outside its own form field —
// as translation keys rather than text, so the form, the pending table and the
// version history all name a setting the same way in every language.
//
// `as const` keeps the values literal types, which is what lets t() check them
// against the catalogue.
export const CONFIG_FIELD_LABEL_KEYS = {
  intervalSeconds: 'settings:config.field.intervalSeconds',
  sleepBetween: 'settings:config.field.sleepBetween',
  fixTimeoutSeconds: 'settings:config.field.fixTimeoutSeconds',
  queueMaxFixes: 'settings:config.field.queueMaxFixes',
  retryIntervalHours: 'settings:config.field.retryIntervalHours',
  retryMaxAgeHours: 'settings:config.field.retryMaxAgeHours',
  configCheckSeconds: 'settings:config.field.configCheckSeconds',
  motionEnabled: 'settings:config.field.motionEnabled',
  motionThresholdMg: 'settings:config.field.motionThresholdMg',
  motionSpeedKmph: 'settings:config.field.motionSpeedKmph',
  motionWakeWaitSeconds: 'settings:config.field.motionWakeWaitSeconds',
  motionStopWaitSeconds: 'settings:config.field.motionStopWaitSeconds',
  movingIntervalSeconds: 'settings:config.field.movingIntervalSeconds',
  movingSleepBetween: 'settings:config.field.movingSleepBetween',
  movingFixTimeoutSeconds: 'settings:config.field.movingFixTimeoutSeconds',
  bluetoothEnabled: 'settings:config.field.bluetoothEnabled',
  bluetoothIntervalSeconds: 'settings:config.field.bluetoothIntervalSeconds',
  bluetoothSearchSeconds: 'settings:config.field.bluetoothSearchSeconds',
} as const satisfies Record<keyof DeviceConfigValuesDto, string>

// Which settings differ between two revisions. Returns keys in CONFIG_FIELD_ORDER
// order so the pending table reads the same way as the form above it.
export function diffConfig(
  left: DeviceConfigValuesDto,
  right: DeviceConfigValuesDto,
): (keyof DeviceConfigValuesDto)[] {
  return CONFIG_FIELD_ORDER.filter((key) => left[key] !== right[key])
}

// Render one setting's value the way a person reads it, units included. Used by
// the pending table and the per-field notes, so a value is never shown as a bare
// number in one place and "5 minutes" in another.
export function formatConfigValue(
  key: keyof DeviceConfigValuesDto,
  values: DeviceConfigValuesDto,
): string {
  switch (key) {
    case 'sleepBetween':
    case 'movingSleepBetween':
    case 'motionEnabled':
    case 'bluetoothEnabled':
      return values[key] ? i18n.t('common:onOff.on') : i18n.t('common:onOff.off')
    case 'intervalSeconds':
    case 'movingIntervalSeconds':
    case 'fixTimeoutSeconds':
    case 'movingFixTimeoutSeconds':
    case 'configCheckSeconds':
    case 'motionWakeWaitSeconds':
    case 'motionStopWaitSeconds':
    case 'bluetoothIntervalSeconds':
    case 'bluetoothSearchSeconds':
      return i18n.t('common:units.abbrevSeconds', { value: values[key] })
    case 'queueMaxFixes':
      return i18n.t('settings:config.fixesCount', {
        count: values[key],
        value: formatInteger(values[key]),
      })
    case 'retryIntervalHours':
      return i18n.t('common:units.abbrevHours', { value: values[key] })
    case 'retryMaxAgeHours':
      // 0 is not "zero hours", it is the deliberate "keep retrying forever".
      return values[key] === 0
        ? i18n.t('common:relative.never')
        : i18n.t('common:units.abbrevHours', { value: values[key] })
    case 'motionThresholdMg':
      return i18n.t('settings:config.milliG', { value: values.motionThresholdMg })
    case 'motionSpeedKmph':
      return i18n.t('settings:config.kilometresPerHour', { value: values.motionSpeedKmph })
  }
}

// Turn a number of seconds into the phrase a person would use. The form shows
// this live beside the input, so "300" reads as "every 5 minutes" while typing.
export function describeSeconds(seconds: number): string {
  if (!Number.isFinite(seconds) || seconds <= 0) {
    return ''
  }
  if (seconds < 60) {
    return describeRounded(seconds, 'second')
  }
  if (seconds < 3600) {
    return describeRounded(seconds / 60, 'minute')
  }
  if (seconds < 86400) {
    return describeRounded(seconds / 3600, 'hour')
  }
  return describeRounded(seconds / 86400, 'day')
}

// The "every 5 minutes · deep sleep" line a folded group of the form shows in its
// header. Interval and sleep are what people tell one mode from another by — the
// same reason the schedule's profile cards lead with them — and the reporting
// group and the standby/moving blocks around it both show this, so it is built
// once rather than worded twice.
export function describeReportingSummary(values: DeviceConfigValuesDto, keys: ModeKeys): string {
  return [
    i18n.t('settings:config.everyDuration', { duration: describeSeconds(values[keys.interval]) }),
    values[keys.sleepBetween]
      ? i18n.t('settings:config.summary.sleepOn')
      : i18n.t('settings:config.summary.sleepOff'),
  ].join(' · ')
}

// Same idea for a count of hours, used by the two retry fields.
export function describeHours(hours: number): string {
  if (!Number.isFinite(hours) || hours <= 0) {
    return ''
  }
  if (hours < 24) {
    return describeRounded(hours, 'hour')
  }
  return describeRounded(hours / 24, 'day')
}

// How long the SD queue can absorb an outage, given how often fixes go into it.
//
// This is the whole reason the queue cap is exposed as a count rather than a
// duration: one fix is queued per reporting cycle, so entries × interval is the
// span it covers — but the queue file holds bare ciphertext with no timestamps,
// so the device cannot compute this itself. The dashboard does it instead.
export function estimateQueueSpan(maxFixes: number, intervalSeconds: number): string {
  if (!Number.isFinite(maxFixes) || !Number.isFinite(intervalSeconds)) {
    return ''
  }
  if (maxFixes <= 0 || intervalSeconds <= 0) {
    return ''
  }
  return i18n.t('settings:config.queueSpan', {
    duration: describeSeconds(maxFixes * intervalSeconds),
  })
}

// The same estimate for a tracker with motion wake on, where the one queue cap
// is shared by two intervals: it fills one fix per cycle of whichever set is in
// force, so how long it lasts depends on whether the car is parked or driving.
// Both are given rather than the worse one, because an outage while parked is
// the common case and reading only the driving figure would undersell it.
export function estimateQueueSpanByMode(
  maxFixes: number,
  standbyIntervalSeconds: number,
  movingIntervalSeconds: number,
): string {
  if (!Number.isFinite(maxFixes) || maxFixes <= 0) {
    return ''
  }
  if (!Number.isFinite(standbyIntervalSeconds) || standbyIntervalSeconds <= 0) {
    return ''
  }
  if (!Number.isFinite(movingIntervalSeconds) || movingIntervalSeconds <= 0) {
    return ''
  }
  return i18n.t('settings:config.queueSpanByMode', {
    standby: describeSeconds(maxFixes * standbyIntervalSeconds),
    moving: describeSeconds(maxFixes * movingIntervalSeconds),
  })
}

// The accelerometer's wake threshold is a register counting in 62.5 mg steps, so
// the number typed in milli-g is not the threshold the sensor ends up with: the
// firmware rounds it to the nearest step, clamped to the register's 1 … 255.
// 63 mg is therefore step 1 — 62.5 mg, the most sensitive setting there is.
export const MOTION_STEP_MG = 62.5

// Returns null for something that is not a number, so the hint can stay empty
// while the field is being typed into.
export function motionThresholdStep(mg: number): { step: number; thresholdMg: number } | null {
  if (!Number.isFinite(mg)) {
    return null
  }
  const step: number = Math.min(255, Math.max(1, Math.round(mg / MOTION_STEP_MG)))
  return { step, thresholdMg: step * MOTION_STEP_MG }
}

// The live line under the threshold input: what the typed value actually
// becomes on the sensor. Same job as estimateQueueSpan — turn a bare number into
// the consequence a person cares about — and it lives here for the same reason.
export function describeMotionThreshold(mg: number): string {
  const resolved = motionThresholdStep(mg)
  if (resolved === null) {
    return ''
  }
  return i18n.t('settings:config.motionThresholdStep', {
    step: resolved.step,
    mg: formatCompact(resolved.thresholdMg, 1),
    // A step is a multiple of 1/16 g, so four decimals is always exact.
    g: formatCompact(resolved.thresholdMg / 1000, 4),
  })
}

// formatNumber with the trailing zeros taken off — "125", "62.5", "0.0625" —
// for values that are exact fractions rather than measurements.
function formatCompact(value: number, maxDecimals: number): string {
  for (let decimals = 0; decimals < maxDecimals; decimals += 1) {
    if (Number(value.toFixed(decimals)) === value) {
      return formatNumber(value, decimals)
    }
  }
  return formatNumber(value, maxDecimals)
}

// One decimal place, but only when it carries information: "5 minutes", not
// "5.0 minutes", and "1 day" rather than "1 days".
//
// The plural form is i18next's job rather than a trailing "s": Czech needs
// one/few/many/other here, and English's two forms are not a subset of that
// anyone can fake. `count` is the rounded NUMBER, so the plural rule sees 1.5
// as "other"; `value` carries the already-formatted text that is displayed.
function describeRounded(value: number, unit: 'second' | 'minute' | 'hour' | 'day'): string {
  const rounded: number = Math.round(value * 10) / 10
  const text: string = Number.isInteger(rounded)
    ? formatInteger(rounded)
    : formatNumber(rounded, 1)

  switch (unit) {
    case 'second':
      return i18n.t('common:duration.seconds', { count: rounded, value: text })
    case 'minute':
      return i18n.t('common:duration.minutes', { count: rounded, value: text })
    case 'hour':
      return i18n.t('common:duration.hours', { count: rounded, value: text })
    case 'day':
      return i18n.t('common:duration.days', { count: rounded, value: text })
  }
}

// Mirrors the API's [Range] attributes and the firmware's clamps. Returns the
// first problem found, phrased for a person, or null when everything is in range.
//
// Shared by the settings form and the schedule's profile editor: a profile is
// not a lesser kind of configuration, and a value the API would reject on one
// must not become reachable through the other.
export function validateConfigRanges(values: DeviceConfigValuesDto): string | null {
  const checks: { key: keyof typeof CONFIG_LIMITS; value: number }[] = [
    { key: 'intervalSeconds', value: values.intervalSeconds },
    { key: 'fixTimeoutSeconds', value: values.fixTimeoutSeconds },
    { key: 'queueMaxFixes', value: values.queueMaxFixes },
    { key: 'retryIntervalHours', value: values.retryIntervalHours },
    { key: 'retryMaxAgeHours', value: values.retryMaxAgeHours },
    { key: 'configCheckSeconds', value: values.configCheckSeconds },
    { key: 'motionThresholdMg', value: values.motionThresholdMg },
    { key: 'motionSpeedKmph', value: values.motionSpeedKmph },
    { key: 'motionWakeWaitSeconds', value: values.motionWakeWaitSeconds },
    { key: 'motionStopWaitSeconds', value: values.motionStopWaitSeconds },
    { key: 'movingIntervalSeconds', value: values.movingIntervalSeconds },
    { key: 'movingFixTimeoutSeconds', value: values.movingFixTimeoutSeconds },
    { key: 'bluetoothIntervalSeconds', value: values.bluetoothIntervalSeconds },
    { key: 'bluetoothSearchSeconds', value: values.bluetoothSearchSeconds },
  ]

  for (const check of checks) {
    const limit = CONFIG_LIMITS[check.key]
    if (!Number.isInteger(check.value) || check.value < limit.min || check.value > limit.max) {
      return i18n.t('settings:config.outOfRange', {
        field: i18n.t(CONFIG_FIELD_LABEL_KEYS[check.key]),
        min: formatInteger(limit.min),
        max: formatInteger(limit.max),
      })
    }
  }

  return null
}

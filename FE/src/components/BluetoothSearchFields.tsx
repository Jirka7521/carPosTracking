// ---------------------------------------------------------------------------
// BluetoothSearchFields — whether the tracker looks for its known Bluetooth
// devices when the car moves, how often it looks again, and for how long.
//
// Shown in Normal and Expert mode alike: how soon an unknown driver is noticed is
// the owner's decision, not tuning. Only with motion wake on — without it the
// tracker never learns that the car moved, so it never searches.
//
// Stateless, like the other groups of ConfigValuesFields.
// ---------------------------------------------------------------------------

import type { ReactNode } from 'react'
import { useTranslation } from 'react-i18next'
import type { DeviceConfigValuesDto } from '../services/apiTypes'
import { CONFIG_FIELD_LABEL_KEYS, CONFIG_LIMITS, describeSeconds } from '../utils/deviceConfig'
import type { TimeUnit } from '../utils/timeUnits'
import { DurationField } from './DurationField'

const INTERVAL_UNITS: readonly TimeUnit[] = ['seconds', 'minutes', 'hours']

// A search tops out at five minutes.
const SEARCH_UNITS: readonly TimeUnit[] = ['seconds', 'minutes']

export type BluetoothSearchFieldsProps = {
  values: DeviceConfigValuesDto
  onChange: <TKey extends keyof DeviceConfigValuesDto>(
    key: TKey,
    value: DeviceConfigValuesDto[TKey],
  ) => void
  // Bumped by the owner when server values are seeded; see ConfigValuesFields.
  seedKey: number
  // The "⚠ Device still on 60 s" note under a field; null where there is none.
  pendingNote: (key: keyof DeviceConfigValuesDto) => ReactNode
  // Prefix for the input ids; see ConfigValuesFields.
  idPrefix: string
}

export function BluetoothSearchFields({
  values,
  onChange,
  seedKey,
  pendingNote,
  idPrefix,
}: BluetoothSearchFieldsProps) {
  const { t } = useTranslation(['settings'])

  return (
    <div className="bt-search">
      <label className="checkbox-field">
        <input
          type="checkbox"
          checked={values.bluetoothEnabled}
          onChange={(event) => onChange('bluetoothEnabled', event.target.checked)}
        />
        <span>{t(CONFIG_FIELD_LABEL_KEYS.bluetoothEnabled)}</span>
      </label>
      {pendingNote('bluetoothEnabled')}

      {values.bluetoothEnabled ? (
        <div className="config-grid">
          <DurationField
            key={`bluetooth-interval-${seedKey}`}
            id={`${idPrefix}-bluetooth-interval`}
            label={t(CONFIG_FIELD_LABEL_KEYS.bluetoothIntervalSeconds)}
            value={values.bluetoothIntervalSeconds}
            baseUnit="seconds"
            units={INTERVAL_UNITS}
            min={CONFIG_LIMITS.bluetoothIntervalSeconds.min}
            max={CONFIG_LIMITS.bluetoothIntervalSeconds.max}
            onChange={(value) => onChange('bluetoothIntervalSeconds', value)}
            hint={t('config.everyDuration', { duration: describeSeconds(values.bluetoothIntervalSeconds) })}
            pendingNote={pendingNote('bluetoothIntervalSeconds')}
            required
          />

          <DurationField
            key={`bluetooth-search-${seedKey}`}
            id={`${idPrefix}-bluetooth-search`}
            label={t(CONFIG_FIELD_LABEL_KEYS.bluetoothSearchSeconds)}
            value={values.bluetoothSearchSeconds}
            baseUnit="seconds"
            units={SEARCH_UNITS}
            min={CONFIG_LIMITS.bluetoothSearchSeconds.min}
            max={CONFIG_LIMITS.bluetoothSearchSeconds.max}
            onChange={(value) => onChange('bluetoothSearchSeconds', value)}
            hint={describeSeconds(values.bluetoothSearchSeconds)}
            pendingNote={pendingNote('bluetoothSearchSeconds')}
            required
          />
        </div>
      ) : null}

      <p className="hint">{t('config.bluetoothHint')}</p>
    </div>
  )
}

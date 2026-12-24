// ============================================================
// BluetoothAlertNotice — the red alert: the car moved, the tracker searched, and
// none of its known Bluetooth devices was there.
//
// Shown on the device's card (compact) and across the top of its page, from the
// same `bluetoothAlert` the API sends with every device, so the two can never
// disagree. It clears itself: the next search that finds a known device takes
// the field away. Renders nothing without an alert, so callers drop it in
// unconditionally, as they do the badges.
// ============================================================

import { useTranslation } from 'react-i18next'
import type { DeviceBluetoothAlertDto } from '../services/apiTypes'
import { formatMoment } from '../utils/bluetooth'

type BluetoothAlertNoticeProps = {
  alert: DeviceBluetoothAlertDto | null
  // The one-line form for a card in the grid.
  compact?: boolean
}

export function BluetoothAlertNotice({ alert, compact = false }: BluetoothAlertNoticeProps) {
  const { t } = useTranslation(['bluetooth'])

  if (alert === null) {
    return null
  }

  const time: string = formatMoment(alert.occurredAt)

  if (compact) {
    return (
      <span className="bt-card-alert">
        <span aria-hidden="true">🚨</span>
        <span>{t('alert.compact', { time })}</span>
      </span>
    )
  }

  return (
    <div className="banner banner--error bt-page-alert" role="alert">
      <span className="banner-icon" aria-hidden="true">🚨</span>
      <div className="banner-text">
        <p className="banner-title">{t('alert.title')}</p>
        <p className="banner-detail">
          {alert.trigger === 'accelerometer'
            ? t('alert.bodyAccelerometer', { time })
            : t('alert.bodyInterval', { time })}
        </p>
      </div>
    </div>
  )
}

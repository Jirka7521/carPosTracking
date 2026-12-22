// ============================================================
// DeviceCard — a single card in the device grid on the Home page.
//
// The entire card is rendered as a React Router <Link> so the whole
// area is keyboard-navigable and screen-reader accessible.
//
// Display name priority (see utils/devices.ts):
//   1. device.customName  — the user's private alias for this device
//   2. device.displayName — the shared name set at registration
//   3. device.deviceId    — the MQTT identity, which always exists
//
// When the label is not the device id, the id is also shown as a
// subtitle so the physical device stays findable.
// ============================================================

import { Link } from 'react-router-dom'
import { useTranslation } from 'react-i18next'
import { PermissionBadges } from './PermissionBadges'
import { BatteryBadge } from './BatteryBadge'
import { AccessCountBadge } from './AccessCountBadge'
import { DeviceLinkBadge } from './DeviceLinkBadge'
import { DeviceAddress } from './DeviceAddress'
import { BluetoothAlertNotice } from './BluetoothAlertNotice'
import type { DeviceDto } from '../services/apiTypes'
import { deviceLabel, hasDistinctLabel } from '../utils/devices'
import { formatRelativeTime } from '../utils/dates'
import { formatDate } from '../i18n/format'

// The parent passes a full device object, and whether the viewer has a standing
// maps consent — read once for the whole grid — which the address line needs.
type DeviceCardProps = {
  device: DeviceDto
  showAddress: boolean
}

export function DeviceCard({ device, showAddress }: DeviceCardProps) {
  const { t } = useTranslation(['home', 'common'])

  const deactivatedDate = device.deactivatedAt
    ? formatDate(new Date(device.deactivatedAt))
    : null

  const label = deviceLabel(device)

  return (
    /*
     * The entire card is a Link so keyboard users can tab to it and
     * screen readers announce it as a navigation element.
     */
    <Link
      to={`/device/${encodeURIComponent(device.deviceId)}/map`}
      className={`device-card${device.bluetoothAlert === null ? '' : ' device-card--alert'}`}
      aria-label={t('home:card.open', { label })}
    >
      {/* Display name + battery + status badge row */}
      <div className="device-card-header">
        <span className="device-card-uuid">{label}</span>

        <div className="device-card-badges">
          {/* Who can see this vehicle: accounts with a grant, plus any share
              link that is live right now. Leftmost so the badges that can
              signal a problem keep the end of the row. */}
          <AccessCountBadge counts={device.accessCounts} />

          {/* Battery from the latest fix; renders nothing when the device sent
              none, so a sensor-less device shows no empty slot. */}
          <BatteryBadge value={device.lastBatteryPct} />

          {/* Connected, or offline and why. Renders nothing for firmware that
              sends no status messages, like the battery badge does. */}
          <DeviceLinkBadge device={device} />

          <span
            className={`status-badge ${device.isActive ? 'status-badge--active' : 'status-badge--inactive'}`}
          >
            {device.isActive ? t('common:deviceState.active') : t('common:deviceState.inactive')}
          </span>
        </div>
      </div>

      {/* The car moved with none of its known Bluetooth devices nearby. First,
          because it is the one thing on a card that may need acting on now. */}
      <BluetoothAlertNotice alert={device.bluetoothAlert} compact />

      {/* Show the MQTT device id as a subtitle when the label differs from it,
          so the underlying identifier is still visible. */}
      {hasDistinctLabel(device) ? (
        <div className="device-card-meta" style={{ fontFamily: 'monospace', fontSize: '0.75rem' }}>
          {device.deviceId}
        </div>
      ) : null}

      {/* When a retired device was retired. An active one shows no date: when it
          was registered says nothing about the car today, and the device's
          Settings tab still has it. */}
      {device.isActive ? null : (
        <div className="device-card-meta">
          {t('home:card.deactivated', { date: deactivatedDate ?? '' })}
        </div>
      )}

      {/* Liveness by fix. This only moves when a real fix arrives — "never
          reported" usually means the firmware has not been flashed with this
          device's config yet. The link badge above covers the connection. */}
      {device.isActive ? (
        <div className="device-card-meta">
          {t('home:card.lastFix', { when: formatRelativeTime(device.lastSeenAt) })}
        </div>
      ) : null}

      {/* Where that fix was, in words — only with a standing maps consent,
          since the position goes to Google for it. */}
      {device.isActive ? (
        <DeviceAddress device={device} enabled={showAddress} className="device-card-meta device-address" />
      ) : null}

      {/* What the current user is allowed to do on this device */}
      <PermissionBadges permissions={device.permissions} />

      {/* Call-to-action link text */}
      <div className="device-card-footer">
        <span className="btn btn-secondary btn-sm">{t('home:card.openCta')}</span>
      </div>
    </Link>
  )
}

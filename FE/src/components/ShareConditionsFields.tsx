// ============================================================
// ShareConditionsFields — the optional conditions in the share link form: only
// with a known Bluetooth device in the car, only inside an area, or both.
//
// The period is not here because it is not optional. The conditions never decide
// whether the link works, only which positions it shows — and the recipient is
// never told that they exist, which the hint says, because the creator has to
// know what the other person will see.
//
// A device that has been removed from the tracker since the link was made stays
// in the list, marked, for as long as the link has it: old positions still count
// through it, and dropping it silently would change the link behind the
// creator's back.
// ============================================================

import { useEffect, useState } from 'react'
import { useTranslation } from 'react-i18next'
import { fetchBluetoothOverview } from '../services/apiClient'
import type { ShareLinkBluetoothDeviceDto } from '../services/apiTypes'
import type { ShareConditions } from '../utils/shareConditions'
import { ShareZoneField } from './ShareZoneField'

type ShareConditionsFieldsProps = {
  deviceId: string
  conditions: ShareConditions
  // The devices the edited link already has; empty for a new link.
  linkDevices: readonly ShareLinkBluetoothDeviceDto[]
  onChange: (conditions: ShareConditions) => void
}

export function ShareConditionsFields({
  deviceId,
  conditions,
  linkDevices,
  onChange,
}: ShareConditionsFieldsProps) {
  const { t } = useTranslation(['share', 'errors'])
  // Null until loaded.
  const [known, setKnown] = useState<ShareLinkBluetoothDeviceDto[] | null>(null)
  const [hasLoadFailed, setHasLoadFailed] = useState<boolean>(false)

  useEffect(() => {
    let canceled = false
    fetchBluetoothOverview(deviceId)
      .then((overview) => {
        if (!canceled) {
          setKnown(overview.devices.map(({ id, name }) => ({ id, name, isRemoved: false })))
        }
      })
      .catch(() => {
        if (!canceled) {
          setHasLoadFailed(true)
        }
      })
    return () => {
      canceled = true
    }
  }, [deviceId])

  const chosen: string[] | null = conditions.bluetoothDeviceIds
  const current: ShareLinkBluetoothDeviceDto[] = known ?? []
  const devices: ShareLinkBluetoothDeviceDto[] = [
    ...current,
    ...linkDevices.filter((device) => current.every((other) => other.id !== device.id)),
  ]
  const hasNoDevices: boolean = known !== null && devices.length === 0

  function toggleDevice(id: string, isChosen: boolean): void {
    const others: string[] = (chosen ?? []).filter((other) => other !== id)
    onChange({ ...conditions, bluetoothDeviceIds: isChosen ? [...others, id] : others })
  }

  return (
    <fieldset className="share-form-extras">
      <legend className="form-label">{t('share:conditions.title')}</legend>
      <p className="hint">{t('share:conditions.hint')}</p>

      <label className="checkbox-field">
        <input
          type="checkbox"
          checked={chosen !== null}
          disabled={hasNoDevices && chosen === null}
          onChange={(event) => onChange({ ...conditions, bluetoothDeviceIds: event.target.checked ? [] : null })}
        />
        <span>{t('share:conditions.bluetooth')}</span>
      </label>

      {hasNoDevices ? <p className="hint">{t('share:conditions.bluetoothNone')}</p> : null}
      {hasLoadFailed ? (
        <p className="form-message form-message--error">{t('errors:loadBluetoothFailed')}</p>
      ) : null}

      {chosen !== null ? (
        <div className="share-condition-body">
          {devices.map((device) => (
            <label className="checkbox-field" key={device.id}>
              <input
                type="checkbox"
                checked={chosen.includes(device.id)}
                onChange={(event) => toggleDevice(device.id, event.target.checked)}
              />
              <span>
                {device.isRemoved ? t('share:conditions.removedDevice', { name: device.name }) : device.name}
              </span>
            </label>
          ))}
          <p className="hint" role="status">
            {chosen.length === 0 ? t('share:conditions.bluetoothChoose') : t('share:conditions.bluetoothHint')}
          </p>
        </div>
      ) : null}

      <label className="checkbox-field">
        <input
          type="checkbox"
          checked={conditions.zone !== null}
          onChange={(event) => onChange({ ...conditions, zone: event.target.checked ? [] : null })}
        />
        <span>{t('share:conditions.zone')}</span>
      </label>

      {conditions.zone !== null ? (
        <div className="share-condition-body">
          <ShareZoneField
            deviceId={deviceId}
            points={conditions.zone}
            onChange={(zone) => onChange({ ...conditions, zone })}
          />
        </div>
      ) : null}
    </fieldset>
  )
}

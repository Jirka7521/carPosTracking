// ============================================================
// BluetoothDeviceRow — one known Bluetooth device in the Settings tab: its name,
// who added it and when, when it was last seen, how well it is protected, and —
// for whoever may change settings — renaming and removing it.
//
// Both edits happen in place. The row makes the calls itself and tells its owner
// to re-read the list, so a slow save locks this row and no other.
// ============================================================

import { useState } from 'react'
import type { FormEvent } from 'react'
import { useTranslation } from 'react-i18next'
import { formatDate } from '../i18n/format'
import { removeBluetoothDevice, updateBluetoothDevice } from '../services/apiClient'
import type { BluetoothCategory, BluetoothDeviceDto } from '../services/apiTypes'
import { CATEGORY_ICONS, CATEGORY_LABEL_KEYS } from '../utils/bluetooth'
import { formatRelativeTime, parseApiTimestamp } from '../utils/dates'
import { describeError } from '../utils/errors'
import { BluetoothNameFields } from './BluetoothNameFields'
import { BluetoothProtectionPill } from './BluetoothProtectionPill'

type BluetoothDeviceRowProps = {
  deviceId: string
  device: BluetoothDeviceDto
  canManage: boolean
  // Called after a saved change; the owner re-reads the list.
  onChanged: () => void
}

export function BluetoothDeviceRow({ deviceId, device, canManage, onChanged }: BluetoothDeviceRowProps) {
  const { t } = useTranslation(['bluetooth', 'common', 'errors'])

  const [mode, setMode] = useState<'view' | 'rename' | 'remove'>('view')
  const [name, setName] = useState<string>(device.name)
  const [category, setCategory] = useState<BluetoothCategory>(device.category)
  const [isBusy, setIsBusy] = useState<boolean>(false)
  const [errorMessage, setErrorMessage] = useState<string>('')

  function open(next: 'rename' | 'remove'): void {
    setName(device.name)
    setCategory(device.category)
    setErrorMessage('')
    setMode(next)
  }

  async function run(action: () => Promise<void>, fallback: string): Promise<void> {
    setIsBusy(true)
    setErrorMessage('')
    try {
      await action()
      setMode('view')
      onChanged()
    } catch (error) {
      setErrorMessage(describeError(error, fallback))
    } finally {
      setIsBusy(false)
    }
  }

  function handleRename(event: FormEvent<HTMLFormElement>): void {
    event.preventDefault()
    const trimmed: string = name.trim()
    if (trimmed.length === 0) {
      return
    }
    void run(
      () => updateBluetoothDevice(deviceId, device.id, { name: trimmed, category }),
      t('errors:renameBluetoothFailed'),
    )
  }

  const addedOn: Date | null = parseApiTimestamp(device.addedAt)
  const addedDate: string = addedOn === null ? '—' : formatDate(addedOn)

  return (
    <li className="bt-device">
      <div className="bt-device-main">
        <span className="bt-device-icon" aria-hidden="true">{CATEGORY_ICONS[device.category]}</span>
        <div className="bt-device-text">
          <strong className="bt-device-name">{device.name}</strong>
          <span className="hint">
            {device.addedByName === null
              ? t('bluetooth:row.added', { date: addedDate })
              : t('bluetooth:row.addedBy', { name: device.addedByName, date: addedDate })}
          </span>
          <span className="hint">
            {device.lastSeenAt === null
              ? t('bluetooth:row.neverSeen')
              : t('bluetooth:row.lastSeen', { when: formatRelativeTime(device.lastSeenAt) })}
          </span>
        </div>
        <span className="bt-kind">{t(CATEGORY_LABEL_KEYS[device.category])}</span>
        <BluetoothProtectionPill protection={device.protection} />
        {canManage && mode === 'view' ? (
          <span className="bt-device-actions">
            <button type="button" className="btn btn-secondary btn-sm" onClick={() => open('rename')}>
              {t('bluetooth:row.rename')}
            </button>
            <button type="button" className="btn btn-danger btn-sm" onClick={() => open('remove')}>
              {t('common:actions.remove')}
            </button>
          </span>
        ) : null}
      </div>

      {device.missingSince !== null ? (
        <div className="banner banner--warning" role="status">
          <span className="banner-icon" aria-hidden="true">⚠</span>
          <span className="banner-text">{t('bluetooth:row.missing')}</span>
        </div>
      ) : null}

      {mode === 'rename' ? (
        <form className="bt-device-form" onSubmit={handleRename}>
          <BluetoothNameFields
            idPrefix={`bt-${device.id}`}
            name={name}
            category={category}
            onNameChange={setName}
            onCategoryChange={setCategory}
            disabled={isBusy}
          />
          <div className="bt-form-actions">
            <button
              type="button"
              className="btn btn-secondary btn-sm"
              onClick={() => setMode('view')}
              disabled={isBusy}
            >
              {t('common:actions.cancel')}
            </button>
            <button
              type="submit"
              className="btn btn-primary btn-sm"
              disabled={isBusy || name.trim().length === 0}
            >
              {isBusy ? t('common:actions.saving') : t('common:actions.saveChanges')}
            </button>
          </div>
        </form>
      ) : null}

      {mode === 'remove' ? (
        <div className="bt-device-form">
          <p>{t('bluetooth:row.removePrompt', { name: device.name })}</p>
          <div className="bt-form-actions">
            <button
              type="button"
              className="btn btn-secondary btn-sm"
              onClick={() => setMode('view')}
              disabled={isBusy}
            >
              {t('common:actions.cancel')}
            </button>
            <button
              type="button"
              className="btn btn-danger-solid btn-sm"
              onClick={() =>
                void run(
                  () => removeBluetoothDevice(deviceId, device.id),
                  t('errors:removeBluetoothFailed'),
                )
              }
              disabled={isBusy}
            >
              {t('common:actions.remove')}
            </button>
          </div>
        </div>
      ) : null}

      {errorMessage.length > 0 ? (
        <p className="form-message form-message--error" role="alert">{errorMessage}</p>
      ) : null}
    </li>
  )
}

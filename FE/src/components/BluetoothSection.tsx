// ============================================================
// BluetoothSection — the Settings tab's "Known Bluetooth devices": the phones,
// watches and tags this tracker recognises, and adding another.
//
// Everybody with access sees the list, because they see the alerts it causes.
// Changing it needs canModifySettings; the API re-checks every call.
//
// Before a tracker can pair anything it needs firmware that knows Bluetooth and a
// key to check the server's commands with, so this section also says which of the
// two is missing rather than offering a button that cannot work.
//
// It follows the tab's shared timer: "last seen" moves on its own, and so does a
// pairing left waiting for a sleeping tracker.
// ============================================================

import { useEffect, useRef, useState } from 'react'
import { useTranslation } from 'react-i18next'
import {
  createBluetoothCommandKey,
  fetchBluetoothOverview,
  fetchBluetoothPairing,
  startBluetoothPairing,
} from '../services/apiClient'
import type { BluetoothOverviewDto, BluetoothPairingDto } from '../services/apiTypes'
import { isPairingActive } from '../utils/bluetooth'
import { describeError } from '../utils/errors'
import { BluetoothDeviceRow } from './BluetoothDeviceRow'
import { BluetoothPairingDialog } from './BluetoothPairingDialog'

type BluetoothSectionProps = {
  deviceId: string
  canManage: boolean
  // False for a deleted tracker: the list stays readable, nothing can be added.
  isActive: boolean
  // The tab's refresh token; a tick re-reads the list quietly.
  refreshToken: number
}

export function BluetoothSection({ deviceId, canManage, isActive, refreshToken }: BluetoothSectionProps) {
  const { t } = useTranslation(['bluetooth', 'common', 'errors'])

  const [overview, setOverview] = useState<BluetoothOverviewDto | null>(null)
  const [pairing, setPairing] = useState<BluetoothPairingDto | null>(null)
  const [dialogSession, setDialogSession] = useState<BluetoothPairingDto | null>(null)
  const [loadError, setLoadError] = useState<string>('')
  const [actionError, setActionError] = useState<string>('')
  const [isBusy, setIsBusy] = useState<boolean>(false)
  // Bumped by a change made here.
  const [changeToken, setChangeToken] = useState<number>(0)

  // The device on screen: only its first load may show an error in place of the
  // list; a failed refresh keeps what is there.
  const loadedDeviceIdRef = useRef<string | null>(null)

  const canEdit: boolean = canManage && isActive

  useEffect(() => {
    let canceled = false
    const isInitial: boolean = loadedDeviceIdRef.current !== deviceId

    const load = async (): Promise<void> => {
      try {
        const loaded: BluetoothOverviewDto = await fetchBluetoothOverview(deviceId)
        // Only somebody who may pair is told about a pairing under way.
        const running: BluetoothPairingDto | null =
          canEdit && loaded.setup === 'ready' ? await fetchBluetoothPairing(deviceId) : null
        if (!canceled) {
          loadedDeviceIdRef.current = deviceId
          setOverview(loaded)
          setPairing(running)
          setLoadError('')
        }
      } catch (error) {
        if (!canceled && isInitial) {
          setLoadError(describeError(error, t('errors:loadBluetoothFailed')))
        }
      }
    }

    void load()
    return () => {
      canceled = true
    }
    // `t` is deliberately absent: a language switch must not refetch.
    // eslint-disable-next-line react-hooks/exhaustive-deps
  }, [deviceId, canEdit, refreshToken, changeToken])

  function reload(): void {
    setChangeToken((current) => current + 1)
  }

  async function handleStart(): Promise<void> {
    setIsBusy(true)
    setActionError('')
    try {
      setDialogSession(await startBluetoothPairing(deviceId))
    } catch (error) {
      setActionError(describeError(error, t('errors:bluetoothPairingFailed')))
      // Most likely somebody else started one; the reload shows it.
      reload()
    } finally {
      setIsBusy(false)
    }
  }

  async function handleCreateKey(): Promise<void> {
    setIsBusy(true)
    setActionError('')
    try {
      setOverview(await createBluetoothCommandKey(deviceId))
    } catch (error) {
      setActionError(describeError(error, t('errors:createBluetoothKeyFailed')))
    } finally {
      setIsBusy(false)
    }
  }

  function handleDialogClose(): void {
    setDialogSession(null)
    reload()
  }

  const isRunning: boolean = pairing !== null && isPairingActive(pairing.state)
  const isFull: boolean = overview !== null && overview.devices.length >= overview.maxDevices

  return (
    <div className="settings-section">
      <div className="settings-section-header">
        <span className="settings-section-icon" aria-hidden="true">📱</span>
        <h3>{t('bluetooth:section.title')}</h3>
        {overview !== null ? (
          <span className="hint bt-count">
            {t('bluetooth:section.count', { value: overview.devices.length, max: overview.maxDevices })}
          </span>
        ) : null}
      </div>

      <div className="settings-section-body">
        <p>{t('bluetooth:section.intro')}</p>

        {loadError.length > 0 ? (
          <div className="banner banner--error" role="alert">{loadError}</div>
        ) : overview === null ? (
          <div className="loading-state" style={{ minHeight: 80 }}>
            <div className="spinner" />
            <span>{t('common:states.loading')}</span>
          </div>
        ) : (
          <>
            {overview.setup === 'needsKey' ? (
              <div className="banner banner--info" role="status">
                <span className="banner-icon" aria-hidden="true">🔑</span>
                <div className="banner-text">
                  <p className="banner-title">{t('bluetooth:setup.needsKeyTitle')}</p>
                  <p className="banner-detail">{t('bluetooth:setup.needsKeyBody')}</p>
                </div>
              </div>
            ) : null}

            {overview.setup === 'needsFirmware' ? (
              <div className="banner banner--info" role="status">
                <span className="banner-icon" aria-hidden="true">🔧</span>
                <div className="banner-text">
                  <p className="banner-title">{t('bluetooth:setup.needsFirmwareTitle')}</p>
                  <p className="banner-detail">{t('bluetooth:setup.needsFirmwareBody')}</p>
                </div>
              </div>
            ) : null}

            {overview.setup === 'needsFirmware' && overview.commandPublicKeyPem !== null ? (
              <details className="bt-key">
                <summary>{t('bluetooth:setup.showKey')}</summary>
                <pre>{overview.commandPublicKeyPem}</pre>
              </details>
            ) : null}

            {isRunning && dialogSession === null && pairing !== null ? (
              <div className="banner banner--info" role="status">
                <span className="banner-icon" aria-hidden="true">🔎</span>
                <div className="banner-text">
                  <p className="banner-title">
                    {pairing.startedByYou
                      ? t('bluetooth:section.runningTitle')
                      : t('bluetooth:section.runningOtherTitle')}
                  </p>
                  {pairing.startedByYou ? (
                    <button
                      type="button"
                      className="btn btn-secondary btn-sm bt-continue"
                      onClick={() => setDialogSession(pairing)}
                    >
                      {t('bluetooth:section.continue')}
                    </button>
                  ) : null}
                </div>
              </div>
            ) : null}

            {overview.devices.length > 0 ? (
              <ul className="bt-devices">
                {overview.devices.map((device) => (
                  <BluetoothDeviceRow
                    key={device.id}
                    deviceId={deviceId}
                    device={device}
                    canManage={canEdit}
                    onChanged={reload}
                  />
                ))}
              </ul>
            ) : overview.setup === 'ready' ? (
              <p className="hint">{t('bluetooth:section.empty')}</p>
            ) : null}

            {actionError.length > 0 ? (
              <div className="banner banner--error" role="alert">{actionError}</div>
            ) : null}

            {canEdit && overview.setup === 'needsKey' ? (
              <button
                type="button"
                className="btn btn-primary"
                onClick={() => void handleCreateKey()}
                disabled={isBusy}
              >
                {t('bluetooth:setup.createKey')}
              </button>
            ) : null}

            {canEdit && overview.setup === 'ready' ? (
              <div className="bt-add">
                <button
                  type="button"
                  className="btn btn-primary"
                  onClick={() => void handleStart()}
                  disabled={isBusy || isFull || isRunning}
                >
                  {t('bluetooth:section.add')}
                </button>
                <span className="hint">
                  {isFull
                    ? t('bluetooth:section.full', { max: overview.maxDevices })
                    : t('bluetooth:section.settingsHint')}
                </span>
              </div>
            ) : null}
          </>
        )}
      </div>

      {dialogSession !== null ? (
        <BluetoothPairingDialog
          deviceId={deviceId}
          initialSession={dialogSession}
          onPaired={reload}
          onClose={handleDialogClose}
        />
      ) : null}
    </div>
  )
}

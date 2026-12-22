// ============================================================
// AccessRemoveDialog — the confirmation before somebody's access to a device is
// taken away, and the one question that comes with it: what happens to the
// Bluetooth devices they added.
//
// Asked every time rather than decided here, because both answers are normal: a
// former partner's phone must stop vouching for the car, while the spare key's tag
// somebody happened to set up should stay. It is left out when they added none.
// ============================================================

import { useEffect, useId, useState } from 'react'
import { useTranslation } from 'react-i18next'
import type { SharedUserData } from './SharedUserCard'

type AccessRemoveDialogProps = {
  user: SharedUserData
  isBusy: boolean
  onConfirm: (removeBluetoothDevices: boolean) => void
  onCancel: () => void
}

export function AccessRemoveDialog({ user, isBusy, onConfirm, onCancel }: AccessRemoveDialogProps) {
  const { t } = useTranslation(['settings', 'common'])
  const titleId: string = useId()
  const bodyId: string = useId()
  const [removeDevices, setRemoveDevices] = useState<boolean>(true)

  const hasDevices: boolean = user.bluetoothDeviceCount > 0

  useEffect(() => {
    function onKeyDown(event: KeyboardEvent): void {
      if (event.key === 'Escape' && !isBusy) {
        onCancel()
      }
    }
    window.addEventListener('keydown', onKeyDown)
    return () => window.removeEventListener('keydown', onKeyDown)
  }, [isBusy, onCancel])

  return (
    <div
      className="modal-backdrop"
      onMouseDown={(event) => {
        if (event.target === event.currentTarget && !isBusy) {
          onCancel()
        }
      }}
    >
      <div
        className="modal-panel"
        role="alertdialog"
        aria-modal="true"
        aria-labelledby={titleId}
        aria-describedby={bodyId}
      >
        <h4 id={titleId} className="modal-title">
          {t('settings:sharing.removeTitle', { email: user.userEmail })}
        </h4>

        <div id={bodyId} className="modal-body">
          <p>{t('settings:sharing.removeBody')}</p>

          {hasDevices ? (
            <fieldset className="bt-remove-choice" disabled={isBusy}>
              <legend>
                {t('settings:sharing.bluetoothQuestion', { count: user.bluetoothDeviceCount })}
              </legend>
              <label className="config-mode-option">
                <input
                  type="radio"
                  name={`${titleId}-bluetooth`}
                  checked={removeDevices}
                  onChange={() => setRemoveDevices(true)}
                />
                <span className="config-mode-option-text">
                  <span className="config-mode-option-label">{t('settings:sharing.bluetoothRemove')}</span>
                  <span className="hint">{t('settings:sharing.bluetoothRemoveHint')}</span>
                </span>
              </label>
              <label className="config-mode-option">
                <input
                  type="radio"
                  name={`${titleId}-bluetooth`}
                  checked={!removeDevices}
                  onChange={() => setRemoveDevices(false)}
                />
                <span className="config-mode-option-text">
                  <span className="config-mode-option-label">{t('settings:sharing.bluetoothKeep')}</span>
                  <span className="hint">{t('settings:sharing.bluetoothKeepHint')}</span>
                </span>
              </label>
            </fieldset>
          ) : null}
        </div>

        <div className="modal-actions">
          <button type="button" className="btn btn-secondary" onClick={onCancel} disabled={isBusy}>
            {t('common:actions.cancel')}
          </button>
          <button
            type="button"
            className="btn btn-danger-solid"
            onClick={() => onConfirm(hasDevices && removeDevices)}
            disabled={isBusy}
          >
            {t('settings:sharing.removeConfirm')}
          </button>
        </div>
      </div>
    </div>
  )
}

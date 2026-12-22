// ============================================================
// BluetoothPairingDialog — adding a known device, from "looking around" to "done".
//
// It shows one session that already runs on the server and follows it by polling:
//
//   waiting  → the tracker is asleep and will answer when it wakes
//   scanning → what it can see; the reader picks one and names it
//   pairing  → the tracker is connecting; the device may ask its owner
//   confirm  → both show six digits, and a person has to say whether they match.
//              That comparison is what makes the pairing impossible to intercept,
//              so there is no way past it and no default answer
//   paired / failed → the outcome
//
// Closing the dialog does NOT end the session: a sleeping tracker can take an
// hour to answer, and nobody should have to keep a window open for it. The
// section behind offers to continue. "Cancel pairing" is what ends it.
//
// The caller starts the session and passes in the first answer, so nothing here
// has to start one from an effect — React would run that twice in development,
// and the second would be refused.
// ============================================================

import { useCallback, useEffect, useId, useRef, useState } from 'react'
import type { FormEvent } from 'react'
import { useTranslation } from 'react-i18next'
import {
  cancelBluetoothPairing,
  confirmBluetoothCode,
  fetchBluetoothPairing,
  selectBluetoothCandidate,
  startBluetoothPairing,
} from '../services/apiClient'
import type {
  BluetoothCandidateDto,
  BluetoothCategory,
  BluetoothPairingDto,
} from '../services/apiTypes'
import { PAIRING_FAILURE_KEYS, isPairingActive } from '../utils/bluetooth'
import { describeError } from '../utils/errors'
import { BluetoothCandidateList } from './BluetoothCandidateList'
import { BluetoothNameFields } from './BluetoothNameFields'

// How often to ask. The tracker sends its list about once a second, and a code
// must not appear on the phone long before it appears here.
const POLL_MS: number = 1500

type BluetoothPairingDialogProps = {
  deviceId: string
  // The session as it was when the dialog was opened.
  initialSession: BluetoothPairingDto
  // A device was added; the owner re-reads its list.
  onPaired: () => void
  onClose: () => void
}

export function BluetoothPairingDialog({
  deviceId,
  initialSession,
  onPaired,
  onClose,
}: BluetoothPairingDialogProps) {
  const { t } = useTranslation(['bluetooth', 'common', 'errors'])
  const titleId: string = useId()

  const [session, setSession] = useState<BluetoothPairingDto>(initialSession)
  const [picked, setPicked] = useState<BluetoothCandidateDto | null>(null)
  const [name, setName] = useState<string>('')
  const [category, setCategory] = useState<BluetoothCategory>('other')
  const [isBusy, setIsBusy] = useState<boolean>(false)
  const [errorMessage, setErrorMessage] = useState<string>('')

  // Counts the reader's own actions. A poll sent before one of them can be
  // answered after it, and would put the old state back on screen.
  const actionRef = useRef<number>(0)

  const isActive: boolean = isPairingActive(session.state)

  // Reported from an effect rather than where the answer arrives, because both a
  // poll and a click can be the one that brings it.
  const isPaired: boolean = session.state === 'paired'
  const onPairedRef = useRef(onPaired)
  useEffect(() => {
    onPairedRef.current = onPaired
  }, [onPaired])
  useEffect(() => {
    if (isPaired) {
      onPairedRef.current()
    }
  }, [isPaired])

  useEffect(() => {
    if (!isActive) {
      return
    }
    let canceled = false
    let timer: number | undefined

    const poll = async (): Promise<void> => {
      const action: number = actionRef.current
      try {
        const next: BluetoothPairingDto = await fetchBluetoothPairing(deviceId)
        if (!canceled && actionRef.current === action) {
          setSession(next)
        }
      } catch {
        // One lost poll says nothing about the pairing; the next one will tell.
      }
      if (!canceled) {
        timer = window.setTimeout(() => void poll(), POLL_MS)
      }
    }

    timer = window.setTimeout(() => void poll(), POLL_MS)
    return () => {
      canceled = true
      window.clearTimeout(timer)
    }
  }, [deviceId, isActive])

  const close = useCallback((): void => {
    if (!isBusy) {
      onClose()
    }
  }, [isBusy, onClose])

  useEffect(() => {
    function onKeyDown(event: KeyboardEvent): void {
      if (event.key === 'Escape') {
        close()
      }
    }
    window.addEventListener('keydown', onKeyDown)
    return () => window.removeEventListener('keydown', onKeyDown)
  }, [close])

  // Runs one step the reader asked for and shows the state it leads to.
  async function step(action: () => Promise<BluetoothPairingDto>): Promise<void> {
    actionRef.current += 1
    setIsBusy(true)
    setErrorMessage('')
    try {
      setSession(await action())
    } catch (error) {
      setErrorMessage(describeError(error, t('errors:bluetoothPairingFailed')))
    } finally {
      actionRef.current += 1
      setIsBusy(false)
    }
  }

  function pick(candidate: BluetoothCandidateDto): void {
    setPicked(candidate)
    setName(candidate.name ?? '')
    setCategory(candidate.category)
    setErrorMessage('')
  }

  function handleSelect(event: FormEvent<HTMLFormElement>): void {
    event.preventDefault()
    const trimmed: string = name.trim()
    if (picked === null || trimmed.length === 0) {
      return
    }
    void step(() =>
      selectBluetoothCandidate(deviceId, { candidate: picked.number, name: trimmed, category }),
    )
  }

  function restart(): void {
    setPicked(null)
    void step(() => startBluetoothPairing(deviceId))
  }

  async function cancel(): Promise<void> {
    actionRef.current += 1
    setIsBusy(true)
    try {
      await cancelBluetoothPairing(deviceId)
      onClose()
    } catch (error) {
      setErrorMessage(describeError(error, t('errors:bluetoothPairingFailed')))
      setIsBusy(false)
    }
  }

  const isNaming: boolean = session.state === 'scanning' && picked !== null
  const isOver: boolean = !isActive

  return (
    <div
      className="modal-backdrop"
      onMouseDown={(event) => {
        if (event.target === event.currentTarget) {
          close()
        }
      }}
    >
      <div className="modal-panel" role="dialog" aria-modal="true" aria-labelledby={titleId}>
        <h4 id={titleId} className="modal-title">{t('bluetooth:pairing.title')}</h4>

        <div className="modal-body">
          {session.state === 'waiting' ? (
            <>
              <div className="bt-progress" role="status">
                <span className="spinner" aria-hidden="true" />
                <strong>{t('bluetooth:pairing.waitingTitle')}</strong>
              </div>
              <p>{t('bluetooth:pairing.waitingBody')}</p>
            </>
          ) : null}

          {session.state === 'scanning' && !isNaming ? (
            <BluetoothCandidateList candidates={session.candidates} onPick={pick} />
          ) : null}

          {isNaming && picked !== null ? (
            <form id={`${titleId}-form`} className="bt-pair-form" onSubmit={handleSelect}>
              <BluetoothNameFields
                idPrefix="bt-pair"
                name={name}
                category={category}
                onNameChange={setName}
                onCategoryChange={setCategory}
                disabled={isBusy}
              />
              {picked.canPair ? (
                <p className="hint">{t('bluetooth:pairing.keepReady')}</p>
              ) : (
                <p className="modal-highlight">{t('bluetooth:pairing.copyableWarning')}</p>
              )}
            </form>
          ) : null}

          {session.state === 'pairing' ? (
            <>
              <div className="bt-progress" role="status">
                <span className="spinner" aria-hidden="true" />
                <strong>{t('bluetooth:pairing.connecting')}</strong>
              </div>
              <p>{t('bluetooth:pairing.connectingBody')}</p>
            </>
          ) : null}

          {session.state === 'confirm' ? (
            <>
              <p>{t('bluetooth:pairing.confirmBody')}</p>
              {/* Read out digit by digit: "482913" as one number helps nobody
                  compare it with a phone. */}
              <p className="bt-code" role="status" aria-label={(session.code ?? '').split('').join(' ')}>
                {formatCode(session.code)}
              </p>
              <p className="hint">{t('bluetooth:pairing.confirmHint')}</p>
            </>
          ) : null}

          {session.state === 'paired' ? (
            <div className="banner banner--success" role="status">
              <span className="banner-icon" aria-hidden="true">✓</span>
              <div className="banner-text">
                <p className="banner-title">{t('bluetooth:pairing.pairedTitle')}</p>
                <p className="banner-detail">{t('bluetooth:pairing.pairedBody')}</p>
              </div>
            </div>
          ) : null}

          {/* 'idle' here means the server forgot the session (it restarted, or the
              outcome expired unread), which for the reader is a failure too. */}
          {session.state === 'failed' || session.state === 'idle' ? (
            <div className="banner banner--error" role="alert">
              <span className="banner-icon" aria-hidden="true">✕</span>
              <div className="banner-text">
                <p className="banner-title">{t('bluetooth:pairing.failedTitle')}</p>
                <p className="banner-detail">{t(PAIRING_FAILURE_KEYS[session.failure ?? 'error'])}</p>
              </div>
            </div>
          ) : null}

          {errorMessage.length > 0 ? (
            <p className="form-message form-message--error" role="alert">{errorMessage}</p>
          ) : null}
        </div>

        <div className="modal-actions">
          {session.state === 'confirm' ? (
            <>
              <button
                type="button"
                className="btn btn-danger"
                onClick={() => void step(() => confirmBluetoothCode(deviceId, { codesMatch: false }))}
                disabled={isBusy}
              >
                {t('bluetooth:pairing.codesDiffer')}
              </button>
              <button
                type="button"
                className="btn btn-primary"
                onClick={() => void step(() => confirmBluetoothCode(deviceId, { codesMatch: true }))}
                disabled={isBusy}
              >
                {t('bluetooth:pairing.codesMatch')}
              </button>
            </>
          ) : isNaming ? (
            <>
              <button
                type="button"
                className="btn btn-secondary"
                onClick={() => setPicked(null)}
                disabled={isBusy}
              >
                {t('bluetooth:pairing.back')}
              </button>
              <button
                type="submit"
                form={`${titleId}-form`}
                className="btn btn-primary"
                disabled={isBusy || name.trim().length === 0}
              >
                {t('bluetooth:pairing.add')}
              </button>
            </>
          ) : isOver ? (
            <>
              <button type="button" className="btn btn-secondary" onClick={restart} disabled={isBusy}>
                {session.state === 'paired' ? t('bluetooth:pairing.addAnother') : t('common:actions.retry')}
              </button>
              <button type="button" className="btn btn-primary" onClick={close} disabled={isBusy}>
                {t('bluetooth:pairing.done')}
              </button>
            </>
          ) : (
            <>
              <button
                type="button"
                className="btn btn-danger"
                onClick={() => void cancel()}
                disabled={isBusy}
              >
                {t('bluetooth:pairing.cancel')}
              </button>
              <button type="button" className="btn btn-secondary" onClick={close} disabled={isBusy}>
                {t('bluetooth:pairing.hide')}
              </button>
            </>
          )}
        </div>
      </div>
    </div>
  )
}

// "482 913", the way phones show it.
function formatCode(code: string | null): string {
  return code === null ? '— — —' : `${code.slice(0, 3)} ${code.slice(3)}`
}

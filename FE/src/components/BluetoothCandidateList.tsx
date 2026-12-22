// ============================================================
// BluetoothCandidateList — the devices in range of the tracker, while a pairing
// is looking around, each with a button to add it.
//
// Most of them belong to people nearby, which is why the list says it is not
// kept: it exists only in the server's memory for as long as the pairing takes.
//
// The order is the tracker's, by discovery, and is left alone. Sorting by signal
// would move rows under the reader's finger every second or two.
// ============================================================

import { useTranslation } from 'react-i18next'
import type { BluetoothCandidateDto } from '../services/apiTypes'
import {
  CATEGORY_ICONS,
  CATEGORY_LABEL_KEYS,
  SIGNAL_LABEL_KEYS,
  signalStrength,
} from '../utils/bluetooth'

type BluetoothCandidateListProps = {
  candidates: readonly BluetoothCandidateDto[]
  onPick: (candidate: BluetoothCandidateDto) => void
}

export function BluetoothCandidateList({ candidates, onPick }: BluetoothCandidateListProps) {
  const { t } = useTranslation(['bluetooth'])

  return (
    <>
      <p>{t('pairing.scanIntro')}</p>

      <ul className="bt-candidates">
        {candidates.map((candidate) => (
          <li key={candidate.number} className="bt-candidate">
            <span className="bt-device-icon" aria-hidden="true">{CATEGORY_ICONS[candidate.category]}</span>
            <span className="bt-device-text">
              <span className="bt-device-name">{candidate.name ?? t('pairing.unnamed')}</span>
              <span className="hint">
                {[
                  t(CATEGORY_LABEL_KEYS[candidate.category]),
                  candidate.signalDbm === null
                    ? null
                    : t(SIGNAL_LABEL_KEYS[signalStrength(candidate.signalDbm)]),
                  candidate.canPair ? null : t('pairing.cannotPair'),
                ]
                  .filter((part) => part !== null)
                  .join(' · ')}
              </span>
            </span>
            <button type="button" className="btn btn-secondary btn-sm" onClick={() => onPick(candidate)}>
              {t('pairing.pick')}
            </button>
          </li>
        ))}
      </ul>

      <div className="bt-progress" role="status">
        <span className="spinner" aria-hidden="true" />
        <span>{t('pairing.scanning')}</span>
      </div>
      <p className="hint">{t('pairing.tagsHint')}</p>
      <p className="hint">{t('pairing.notSaved')}</p>
    </>
  )
}

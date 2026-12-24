// ============================================================
// BluetoothProtectionPill — how hard a known device is to imitate, as one word
// with the explanation in its title.
//
// Worth a place on every row because all three kinds clear the red alert: the
// owner allowed that for tags anybody could copy, and should see which they are.
// ============================================================

import { useTranslation } from 'react-i18next'
import type { BluetoothProtection } from '../services/apiTypes'
import { PROTECTION_HINT_KEYS, PROTECTION_LABEL_KEYS } from '../utils/bluetooth'

export function BluetoothProtectionPill({ protection }: { protection: BluetoothProtection }) {
  // The array form: the label tables carry namespace-qualified keys.
  const { t } = useTranslation(['bluetooth'])

  return (
    <span
      className={`bt-pill ${protection === 'secure' ? 'bt-pill--secure' : 'bt-pill--weak'}`}
      title={t(PROTECTION_HINT_KEYS[protection])}
    >
      {t(PROTECTION_LABEL_KEYS[protection])}
    </span>
  )
}

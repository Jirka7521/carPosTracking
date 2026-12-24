// ============================================================
// BluetoothNameFields — the shared name and the kind of a known Bluetooth device:
// the two things people decide about one, both when it is added and when it is
// renamed.
//
// Stateless: it renders what it is given and reports edits.
// ============================================================

import { useTranslation } from 'react-i18next'
import type { BluetoothCategory } from '../services/apiTypes'
import {
  BLUETOOTH_CATEGORIES,
  CATEGORY_LABEL_KEYS,
  MAX_BLUETOOTH_NAME_LENGTH,
} from '../utils/bluetooth'

type BluetoothNameFieldsProps = {
  // Prefix for the input ids; two of these can be on one page.
  idPrefix: string
  name: string
  category: BluetoothCategory
  onNameChange: (name: string) => void
  onCategoryChange: (category: BluetoothCategory) => void
  disabled: boolean
}

export function BluetoothNameFields({
  idPrefix,
  name,
  category,
  onNameChange,
  onCategoryChange,
  disabled,
}: BluetoothNameFieldsProps) {
  const { t } = useTranslation(['bluetooth'])

  return (
    <div className="bt-name-fields">
      <div className="form-field">
        <label className="form-label" htmlFor={`${idPrefix}-name`}>
          {t('form.name')}
        </label>
        <input
          id={`${idPrefix}-name`}
          className="form-input"
          type="text"
          value={name}
          onChange={(event) => onNameChange(event.target.value)}
          placeholder={t('form.namePlaceholder')}
          maxLength={MAX_BLUETOOTH_NAME_LENGTH}
          disabled={disabled}
          required
          autoFocus
        />
        <span className="hint">{t('form.nameHint')}</span>
      </div>

      <div className="form-field">
        <label className="form-label" htmlFor={`${idPrefix}-category`}>
          {t('form.category')}
        </label>
        <select
          id={`${idPrefix}-category`}
          className="form-input"
          value={category}
          onChange={(event) => onCategoryChange(event.target.value as BluetoothCategory)}
          disabled={disabled}
        >
          {BLUETOOTH_CATEGORIES.map((option) => (
            <option key={option} value={option}>
              {t(CATEGORY_LABEL_KEYS[option])}
            </option>
          ))}
        </select>
      </div>
    </div>
  )
}

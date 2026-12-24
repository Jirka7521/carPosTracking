// ============================================================
// ShareZoneField — the "only inside an area" half of a share link's conditions:
// the drawing map with what it needs around it (the account's map consent, the
// car's position to open on) and the two buttons that take corners away.
//
// A component of its own so that all of this is asked for only once somebody
// ticks the condition, not every time the share form opens.
// ============================================================

import { useEffect, useState } from 'react'
import { useTranslation } from 'react-i18next'
import { useAccountMapsConsent } from '../hooks/useAccountMapsConsent'
import { fetchPositions } from '../services/apiClient'
import type { ShareZonePointDto } from '../services/apiTypes'
import { hasGoogleMapsKey, runtimeConfig } from '../services/runtimeConfig'
import { SHARE_ZONE_POINTS } from '../utils/shareConditions'
import type { PickedPoint } from './LocationPickerMap'
import { ShareZonePickerMap } from './ShareZonePickerMap'

type ShareZoneFieldProps = {
  deviceId: string
  points: ShareZonePointDto[]
  onChange: (points: ShareZonePointDto[]) => void
}

export function ShareZoneField({ deviceId, points, onChange }: ShareZoneFieldProps) {
  const { t } = useTranslation(['share', 'common', 'device'])
  const mapsConsent = useAccountMapsConsent()

  // Whether the map needs somewhere to open before anything is drawn; decided once.
  const [needsInitialView] = useState<boolean>(points.length === 0)
  const [initialView, setInitialView] = useState<PickedPoint | null>(null)

  useEffect(() => {
    if (!needsInitialView) {
      return
    }
    let canceled = false
    fetchPositions(deviceId)
      .then((positions) => {
        const latest = positions[0]
        if (!canceled && latest !== undefined) {
          setInitialView({ latitude: latest.latitude, longitude: latest.longitude })
        }
      })
      .catch(() => {
        // The map then opens on its default view; nothing else depends on it.
      })
    return () => {
      canceled = true
    }
  }, [deviceId, needsInitialView])

  if (!hasGoogleMapsKey() || mapsConsent.status === 'loading') {
    return (
      <div className="map-frame location-picker-frame">
        <div className="map-placeholder">
          <p>{hasGoogleMapsKey() ? t('common:states.loading') : t('device:map.noApiKey')}</p>
        </div>
      </div>
    )
  }

  return (
    <div className="share-zone">
      <p className="hint">{t('share:zone.hint')}</p>

      <ShareZonePickerMap
        apiKey={runtimeConfig.googleMapsApiKey}
        points={points}
        initialView={initialView}
        onChange={onChange}
        hasStandingConsent={mapsConsent.isStanding}
        onGrantStandingConsent={() => {
          mapsConsent.grant().catch(() => undefined)
        }}
      />

      <div className="share-zone-tools">
        <span className="hint" role="status">
          {points.length < SHARE_ZONE_POINTS.min
            ? t('share:zone.needsMore', { value: points.length, min: SHARE_ZONE_POINTS.min })
            : t('share:zone.corners', { count: points.length, max: SHARE_ZONE_POINTS.max })}
        </span>
        <button
          type="button"
          className="btn btn-secondary btn-sm"
          onClick={() => onChange(points.slice(0, -1))}
          disabled={points.length === 0}
        >
          {t('share:zone.undo')}
        </button>
        <button
          type="button"
          className="btn btn-secondary btn-sm"
          onClick={() => onChange([])}
          disabled={points.length === 0}
        >
          {t('share:zone.clear')}
        </button>
      </div>
    </div>
  )
}

// ============================================================
// TripPresence — who was in the car on one trip, as far as the tracker's Bluetooth
// searches can say: a bar per known device from when it was first seen to when it
// was last seen, or the red alert when no search found anybody.
//
// The bars are drawn between searches, so they are only as exact as the search
// interval; the note under them says so. The times are written out beside each bar
// as well, because a bar alone cannot be read to the minute and a screen reader
// cannot see it at all.
//
// Renders nothing for a trip from before the tracker knew any device.
// ============================================================

import { useTranslation } from 'react-i18next'
import { formatTime } from '../i18n/format'
import type { TripSummaryDto } from '../services/apiTypes'
import { CATEGORY_ICONS, describeSpan, presenceScale, spanPlacement } from '../utils/bluetooth'
import type { PresenceScale } from '../utils/bluetooth'
import { BluetoothProtectionPill } from './BluetoothProtectionPill'

export function TripPresence({ trip }: { trip: TripSummaryDto }) {
  const { t } = useTranslation(['bluetooth'])
  const { bluetooth } = trip

  if (bluetooth === null) {
    return null
  }

  if (bluetooth.status === 'none') {
    return (
      <div className="banner banner--error trips-banner" role="alert">
        <span className="banner-icon" aria-hidden="true">🚨</span>
        <div className="banner-text">
          <p className="banner-title">{t('trip.noneTitle')}</p>
          <p className="banner-detail">{t('trip.noneBody', { count: bluetooth.searchCount })}</p>
        </div>
      </div>
    )
  }

  const scale: PresenceScale | null = presenceScale(trip, bluetooth)

  return (
    <section className="trip-presence">
      <header className="trip-presence-head">
        <h4>{t('trip.title')}</h4>
        {bluetooth.status === 'known' ? (
          <span className="bt-pill bt-pill--secure">
            {t('trip.presentCount', { count: bluetooth.devices.length })}
          </span>
        ) : null}
      </header>

      {bluetooth.status === 'noData' || scale === null ? (
        <p className="hint">{t('trip.noData')}</p>
      ) : (
        <>
          <ul className="trip-presence-list">
            {bluetooth.devices.map((device) => (
              <li key={device.id} className="trip-presence-row">
                <span className="trip-presence-name">
                  <span aria-hidden="true">{CATEGORY_ICONS[device.category]}</span>
                  <span className="trip-presence-label">{device.name}</span>
                  {device.protection === 'secure' ? null : (
                    <BluetoothProtectionPill protection={device.protection} />
                  )}
                </span>
                <span className="trip-presence-bar" aria-hidden="true">
                  {device.spans.map((span) => {
                    const { left, width } = spanPlacement(span, scale)
                    return (
                      <span
                        key={span.from}
                        className="trip-presence-span"
                        style={{ left: `${left}%`, width: `${width}%` }}
                      />
                    )
                  })}
                </span>
                <span className="trip-presence-times">{device.spans.map(describeSpan).join(', ')}</span>
              </li>
            ))}
            <li className="trip-presence-row trip-presence-axis" aria-hidden="true">
              <span />
              <span className="trip-presence-ends">
                <span>{formatTime(scale.start)}</span>
                <span>{formatTime(scale.end)}</span>
              </span>
              <span />
            </li>
          </ul>
          {bluetooth.emptySearchCount > 0 ? (
            <p className="hint">
              {t('trip.someEmpty', { count: bluetooth.emptySearchCount, total: bluetooth.searchCount })}
            </p>
          ) : null}
          <p className="hint">{t('trip.accuracy')}</p>
        </>
      )}
    </section>
  )
}

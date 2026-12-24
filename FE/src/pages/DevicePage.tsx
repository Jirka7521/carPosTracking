// ============================================================
// DevicePage — the layout shell for a single device.
//
// This component is mounted at /device/:deviceId — where :deviceId is the
// tracker's MQTT identity, e.g. "GNSS01" — and renders:
//   1. A breadcrumb "← Devices / <device name>"
//   2. A six-tab bar: Map · Positions · Trips · Charts · Events · Settings.
//      Events is shown in Expert mode only (see uiMode/context.ts); its route
//      redirects to the map in Normal mode, so the bar never lacks the active
//      tab.
//   3. An <Outlet /> where the active tab component is rendered
//
// It loads the device from the API on mount and passes the result
// to child tabs via React Router's outlet context so each tab does
// not have to make its own /api/me/devices call.
//
// If the device cannot be found (deleted, access revoked, wrong ID)
// an error state is shown with a "Back to devices" link.
//
// It also owns the device page's ONE auto-refresh timer, and reloads the device
// on every tick. The header shows a battery level and a status badge, both of
// which used to freeze at whatever they were when the page opened; now they
// follow the tracker.
//
// The timer is handed to the child tabs through the context, and every tab uses
// it rather than starting one of its own. That is deliberate: each tab already
// renders a refresh control, so a private timer per tab would put two pills on
// screen ticking out of step, and pressing one tab's Refresh would leave the
// header beside it stale. There is exactly one countdown per device page, and
// whichever control you press advances all of it.
//
// It owns the reader's view choices as well: the date range, the table's sort
// and page size, the ticked chart series and the events filter. A tab is
// unmounted the moment you leave it, so anything it kept itself would reset on
// every switch; held here, a range picked on the map is the range the table
// shows, and a sorted table is still sorted when you come back to it. They live
// in memory only, so leaving the device page starts the next visit fresh.
//
// Child tabs access the shared context using:
//   const { device, reloadDevice } = useOutletContext<DevicePageContext>()
// ============================================================

import { useEffect, useRef, useState } from 'react'
import type { Dispatch, SetStateAction } from 'react'
import { Link, NavLink, Outlet, useParams } from 'react-router-dom'
import { useTranslation } from 'react-i18next'
import { fetchMyDevices } from '../services/apiClient'
import type { DeviceDto } from '../services/apiTypes'
import type { DateRange } from '../utils/dates'
import { getDefaultDateRange } from '../utils/dates'
import { deviceLabel, hasDistinctLabel } from '../utils/devices'
import type { SeriesKey } from '../utils/telemetry'
import { DEFAULT_CHART_SERIES } from '../utils/telemetry'
import type { PageSize, Sort } from './PositionListTab'
import type { SeverityFilter } from './DeviceEventsTab'
import { BatteryBadge } from '../components/BatteryBadge'
import { AccessCountBadge } from '../components/AccessCountBadge'
import { DeviceLinkBadge } from '../components/DeviceLinkBadge'
import { DeviceAddress } from '../components/DeviceAddress'
import { BluetoothAlertNotice } from '../components/BluetoothAlertNotice'
import { useAccountMapsConsent } from '../hooks/useAccountMapsConsent'
import { useAutoRefresh } from '../hooks/useAutoRefresh'
import type { AutoRefresh } from '../hooks/useAutoRefresh'
import { useUiMode } from '../uiMode/useUiMode'
import { describeError } from '../utils/errors'

// The cadence every load on this page runs at — the device here, and the
// positions each tab fetches off the same token.
const AUTO_REFRESH_SEC = 30

// ---- Shared context type ----
// Exported so child tab components can import the type and call
// useOutletContext<DevicePageContext>() safely.
export type DevicePageContext = {
  // The loaded device object (guaranteed non-null when context is available)
  device: DeviceDto

  // Lets a tab (e.g. settings) trigger a fresh device load — for example
  // after the user deletes the device we want to update the status badge.
  reloadDevice: () => Promise<void>

  // Apply a partial update to the device in the parent state so the
  // breadcrumb, heading, and all tabs reflect the change immediately
  // without a round-trip to the server.
  updateDevice: (patch: Partial<DeviceDto>) => void

  // This page's shared refresh timer. A tab that wants to reload something of
  // its own puts `autoRefresh.token` in its load effect's deps and renders a
  // RefreshToolbar bound to it; there is one countdown, wherever it is shown.
  autoRefresh: AutoRefresh

  // True while a background reload of the device is in flight — for a tab that
  // renders its own refresh button and wants the spinner to agree.
  isRefreshingDevice: boolean

  // The reader's view choices, shared by every tab and kept across switches —
  // see the banner above. The range is one window for all of them; the rest
  // belong to a single tab but outlive its unmounting.
  dateRange: DateRange
  setDateRange: Dispatch<SetStateAction<DateRange>>
  positionSort: Sort
  setPositionSort: Dispatch<SetStateAction<Sort>>
  positionPageSize: PageSize
  setPositionPageSize: Dispatch<SetStateAction<PageSize>>
  chartSeries: readonly SeriesKey[]
  setChartSeries: Dispatch<SetStateAction<readonly SeriesKey[]>>
  eventFilter: SeverityFilter
  setEventFilter: Dispatch<SetStateAction<SeverityFilter>>
}

export function DevicePage() {
  const { t } = useTranslation(['device', 'common', 'errors'])
  const { isExpert } = useUiMode()

  // :deviceId from the URL — the device's MQTT identity, e.g. "GNSS01".
  const { deviceId } = useParams<{ deviceId: string }>()

  const [device, setDevice] = useState<DeviceDto | null>(null)
  const [isLoading, setIsLoading] = useState<boolean>(true)
  const [isRefreshing, setIsRefreshing] = useState<boolean>(false)
  const [errorMessage, setErrorMessage] = useState<string>('')

  const refresh = useAutoRefresh(AUTO_REFRESH_SEC)

  // The header's address line needs a standing maps consent. Read here, before
  // the early returns below, like every other hook of this page.
  const mapsConsent = useAccountMapsConsent()

  // ---- View choices shared by the tabs ----
  // The range is computed once, when the device page opens — from then on only
  // the reader changes it, so a reload can never move the window under them.
  const [dateRange, setDateRange] = useState<DateRange>(getDefaultDateRange)

  // Seeded to the order the API already returns, so the table's first render is
  // exactly what it was before sorting existed. Like the rest of these it
  // survives a refresh tick and a switch to another device — only the reader
  // changes it.
  const [positionSort, setPositionSort] = useState<Sort>({
    key: 'timestamp',
    dir: 'desc',
  })
  const [positionPageSize, setPositionPageSize] = useState<PageSize>(25)
  const [chartSeries, setChartSeries] = useState<readonly SeriesKey[]>(DEFAULT_CHART_SERIES)
  const [eventFilter, setEventFilter] = useState<SeverityFilter>('all')

  // Which device is actually on screen. It is what separates a first load —
  // which may show the spinner and may blank the page with an error — from a
  // refresh tick, which must do neither.
  const loadedDeviceIdRef = useRef<string | null>(null)

  // Fetches the full device list and picks out the one matching the URL id.
  // The API already filters to devices the caller has access to, so a
  // missing device means either it was deleted or access was revoked.
  // Nothing is set before the first await: a setState reached synchronously
  // from the effect below would render twice before paint. The "still loading"
  // signal for a *changed* :deviceId is derived instead — see isBusy.
  async function loadDevice(): Promise<void> {
    const isInitial: boolean = loadedDeviceIdRef.current !== deviceId
    if (!isInitial) {
      setIsRefreshing(true)
    }

    try {
      const devices = await fetchMyDevices()
      const found = devices.find((d) => d.deviceId === deviceId)
      if (!found) {
        setErrorMessage(t('device:notFoundOrNoAccess'))
      } else {
        loadedDeviceIdRef.current = deviceId ?? null
        setDevice(found)
        setErrorMessage('')
      }
    } catch (error) {
      // A failed refresh tick keeps the page it already has. Replacing a
      // working device view with "Failed to load device." because one poll hit
      // a flaky connection would be worse than the stale battery reading it is
      // trying to correct.
      if (isInitial) {
        setErrorMessage(describeError(error, t('errors:loadDeviceFailed')))
      }
    } finally {
      setIsLoading(false)
      setIsRefreshing(false)
    }
  }

  // Load once on mount (and whenever the URL :deviceId changes).
  //
  // react-hooks/set-state-in-effect is suppressed rather than satisfied: the
  // rule flags any effect that calls a function setting state ANYWHERE in its
  // body — it does not model await boundaries. Every setState in loadDevice()
  // runs after `await fetchMyDevices()`, so there is no synchronous cascading
  // render, which is the thing the rule exists to prevent. Nor can the shape be
  // changed to please it: loadDevice is also handed to the child tabs as
  // reloadDevice, so it cannot move inside this effect (and the rule flags that
  // shape too).
  //
  // refresh.token is in the deps as well, which is what makes the header's
  // battery and last-fix follow the tracker: every tick and every press of
  // "Refresh" bumps it, and loadDevice knows to reload quietly.
  useEffect(() => {
    // eslint-disable-next-line react-hooks/set-state-in-effect
    void loadDevice()
    // eslint-disable-next-line react-hooks/exhaustive-deps
  }, [deviceId, refresh.token])

  // A loaded device whose id no longer matches the URL means :deviceId changed
  // and the fetch for the new one is still in flight. Deriving that beats
  // setting isLoading back to true from the effect, and it renders the spinner
  // rather than one frame of the previously-viewed device.
  const isBusy = isLoading || (device !== null && device.deviceId !== deviceId)

  // ---- Loading state ----
  if (isBusy) {
    return (
      <div className="loading-state" style={{ flex: 1 }}>
        <div className="spinner" aria-hidden="true" />
        <span>{t('device:loading')}</span>
      </div>
    )
  }

  // ---- Error / not-found state ----
  if (errorMessage || device === null) {
    return (
      <div className="error-state" style={{ flex: 1 }}>
        <p>{errorMessage || t('device:notFound')}</p>
        <Link to="/home" className="btn btn-secondary">
          {t('device:backToDevices')}
        </Link>
      </div>
    )
  }

  // ---- Normal render: breadcrumb + tabs + tab content ----
  return (
    <div className="device-page">
      {/* Breadcrumb navigation */}
      <div className="device-page-header">
        <nav className="breadcrumb" aria-label={t('device:breadcrumb')}>
          <Link to="/home">{t('device:devices')}</Link>
          <span className="breadcrumb-sep" aria-hidden="true">›</span>
          {/* Show the user's custom name in the breadcrumb when set */}
          <span>{deviceLabel(device)}</span>
        </nav>

        {/* Device title + active/inactive badge */}
        <div className="device-page-title">
          <div>
            <h2>{deviceLabel(device)}</h2>
            {/* Show the MQTT device id beneath the name so the canonical
                identifier — the one the firmware and broker use — is always
                findable. */}
            {hasDistinctLabel(device) ? (
              <p
                style={{
                  margin: '2px 0 0',
                  fontSize: '0.75rem',
                  fontFamily: 'monospace',
                  opacity: 0.65,
                }}
              >
                {device.deviceId}
              </p>
            ) : null}
            {/* Where the last fix was, in words. Follows the header's refresh,
                but asks Google again only once the car has moved 100 m. */}
            <DeviceAddress device={device} enabled={mapsConsent.isStanding} className="device-address device-page-address" />
          </div>
          <div className="device-card-badges">
            {/* Who can see this vehicle — accounts with a grant plus any live
                share link. The Settings tab is where either is managed. */}
            <AccessCountBadge counts={device.accessCounts} large />

            {/* Battery from the device's most recent fix (⚡ while charging).
                Renders nothing when the device has reported none. Kept current
                by the refresh control beside it. */}
            <BatteryBadge value={device.lastBatteryPct} large />

            {/* Connected, or offline and why ("Sleeping", "Battery low",
                "Connection lost" …), refreshed with the rest of the header.
                The Events tab holds the history behind it. */}
            <DeviceLinkBadge device={device} large />

            <span
              className={`status-badge ${device.isActive ? 'status-badge--active' : 'status-badge--inactive'}`}
            >
              {device.isActive ? t('common:deviceState.active') : t('common:deviceState.inactive')}
            </span>
          </div>
        </div>

        {/* The red alert, above the tabs so it is seen whichever one is open. */}
        <BluetoothAlertNotice alert={device.bluetoothAlert} />
      </div>

      {/*
       * Tab navigation bar.
       * NavLink automatically adds the "active" class when the current URL
       * matches the tab's path — we use `end` to prevent partial matches.
       */}
      <nav className="device-tab-bar" aria-label={t('device:tabs.label')}>
        <NavLink
          to="map"
          className={({ isActive }) => `device-tab${isActive ? ' active' : ''}`}
        >
          🗺 {t('device:tabs.map')}
        </NavLink>

        <NavLink
          to="positions"
          className={({ isActive }) => `device-tab${isActive ? ' active' : ''}`}
        >
          📋 {t('device:tabs.positions')}
        </NavLink>

        {/* Must stay without `end`: a trip's own page lives under trips/, and
            the tab should stay lit there too. */}
        <NavLink
          to="trips"
          className={({ isActive }) => `device-tab${isActive ? ' active' : ''}`}
        >
          🚗 {t('device:tabs.trips')}
        </NavLink>

        <NavLink
          to="charts"
          className={({ isActive }) => `device-tab${isActive ? ' active' : ''}`}
        >
          📈 {t('device:tabs.charts')}
        </NavLink>

        {isExpert ? (
          <NavLink
            to="events"
            className={({ isActive }) => `device-tab${isActive ? ' active' : ''}`}
          >
            📡 {t('device:tabs.events')}
          </NavLink>
        ) : null}

        <NavLink
          to="settings"
          className={({ isActive }) => `device-tab${isActive ? ' active' : ''}`}
        >
          ⚙ {t('device:tabs.settings')}
        </NavLink>
      </nav>

      {/*
       * Tab content: React Router renders the matching child route here.
       * The context object is available to all child tabs via
       * useOutletContext<DevicePageContext>().
       */}
      <div className="device-tab-content">
        <Outlet context={{
          device,
          reloadDevice: loadDevice,
          updateDevice: (patch) => setDevice((d) => d ? { ...d, ...patch } : d),
          autoRefresh: refresh,
          isRefreshingDevice: isRefreshing,
          dateRange,
          setDateRange,
          positionSort,
          setPositionSort,
          positionPageSize,
          setPositionPageSize,
          chartSeries,
          setChartSeries,
          eventFilter,
          setEventFilter,
        } satisfies DevicePageContext} />
      </div>
    </div>
  )
}

// ============================================================
// ShareZonePickerMap — draw the one area of a share link on Google Maps.
//
//   • Clicking the map adds a corner; the last one always joins back to the
//     first, so there is no "finish" step to forget.
//   • Every corner is a pin that can be dragged.
//   • Above the map, PlaceSearchBox moves the view to an address or a place. It
//     adds nothing to the shape.
//
// The corners are ordinary markers and the shape a plain polygon, rather than
// Google's drawing library: that one is deprecated, and an editable
// google.maps.Polygon adds corners of its own halfway along each side.
//
// Behind the same consent gate as every other map (MapsConsentPrompt). The
// parent must not mount it before the account's standing answer is known (see
// hooks/useAccountMapsConsent), because it reads that answer once, at mount.
//
// Controlled: the corners live in the parent.
// ============================================================

import { useEffect, useMemo, useRef, useState } from 'react'
import { useTranslation } from 'react-i18next'
import type { ShareZonePointDto } from '../services/apiTypes'
import { googleApi, loadGoogleMaps } from '../utils/googleMapsLoader'
import { SHARE_ZONE_POINTS } from '../utils/shareConditions'
import type { PickedPoint } from './LocationPickerMap'
import { MapsConsentPrompt } from './MapsConsentPrompt'
import { PlaceSearchBox } from './PlaceSearchBox'

type ShareZonePickerMapProps = {
  apiKey: string
  points: readonly ShareZonePointDto[]
  // Where to look while nothing is drawn — the car's latest fix, say.
  initialView: PickedPoint | null
  onChange: (points: ShareZonePointDto[]) => void
  hasStandingConsent: boolean
  onGrantStandingConsent: () => void
}

// Prague, the app's default when nothing better is known (as in DeviceMap).
const DEFAULT_VIEW: PickedPoint = { latitude: 50.0755, longitude: 14.4378 }
const DEFAULT_ZOOM: number = 12
const PLACE_ZOOM: number = 15

// The purple of the place-rule circle: "an area you drew" looks the same everywhere.
const ZONE_COLOR: string = '#8E24AA'

// Six decimals is about 10 cm — finer than any GNSS fix, coarser than float noise.
const COORDINATE_FACTOR: number = 10 ** 6

type PickerState = {
  map: google.maps.Map | null
  polygon: google.maps.Polygon | null
  corners: google.maps.Marker[]
  // The latest props, for listeners that live outside React.
  points: readonly ShareZonePointDto[]
  onChange: (points: ShareZonePointDto[]) => void
}

function toPoint(latLng: google.maps.LatLng): ShareZonePointDto {
  return {
    latitude: Math.round(latLng.lat() * COORDINATE_FACTOR) / COORDINATE_FACTOR,
    longitude: Math.round(latLng.lng() * COORDINATE_FACTOR) / COORDINATE_FACTOR,
  }
}

function toLatLng(point: PickedPoint): google.maps.LatLngLiteral {
  return { lat: point.latitude, lng: point.longitude }
}

// Module functions rather than inline in the effects: the state object is
// mutated, and the hooks lint rightly refuses that inside a hook's own body.

function updateProps(
  state: PickerState,
  points: readonly ShareZonePointDto[],
  onChange: (points: ShareZonePointDto[]) => void,
): void {
  state.points = points
  state.onChange = onChange
}

function createMap(state: PickerState, container: HTMLElement, view: PickedPoint): void {
  const g = googleApi()
  if (!g?.maps?.Map || state.map) {
    return
  }

  const map = new g.maps.Map(container, {
    center: toLatLng(view),
    zoom: DEFAULT_ZOOM,
    mapTypeControl: false,
    streetViewControl: false,
    fullscreenControl: true,
    clickableIcons: false,
    draggableCursor: 'crosshair',
  })
  map.addListener('click', (event: google.maps.MapMouseEvent) => {
    if (event.latLng && state.points.length < SHARE_ZONE_POINTS.max) {
      state.onChange([...state.points, toPoint(event.latLng)])
    }
  })
  state.map = map

  // A saved zone: show all of it.
  if (state.points.length > 0) {
    const bounds = new g.maps.LatLngBounds()
    state.points.forEach((point) => bounds.extend(toLatLng(point)))
    map.fitBounds(bounds)
  }
}

// Redraws the shape. Corners are moved rather than rebuilt, so the one under the
// pointer survives the redraw its own drag causes.
function syncShape(state: PickerState, points: readonly ShareZonePointDto[], cornerTitle: string): void {
  const g = googleApi()
  if (!g?.maps || !state.map) {
    return
  }

  if (state.polygon === null) {
    state.polygon = new g.maps.Polygon({
      map: state.map,
      // Clicks inside fall through to the map and add a corner there.
      clickable: false,
      strokeColor: ZONE_COLOR,
      strokeOpacity: 0.9,
      strokeWeight: 2,
      fillColor: ZONE_COLOR,
      fillOpacity: 0.12,
    })
  }
  state.polygon.setPath(points.map(toLatLng))

  state.corners.splice(points.length).forEach((corner) => corner.setMap(null))
  points.forEach((point, index) => {
    const existing: google.maps.Marker | undefined = state.corners[index]
    if (existing) {
      existing.setPosition(toLatLng(point))
      return
    }

    const corner = new g.maps.Marker({
      map: state.map,
      position: toLatLng(point),
      draggable: true,
      title: cornerTitle,
      icon: {
        path: g.maps.SymbolPath.CIRCLE,
        scale: 7,
        fillColor: '#ffffff',
        fillOpacity: 1,
        strokeColor: ZONE_COLOR,
        strokeWeight: 3,
      },
    })
    // Only the outline follows the pointer; the form hears the final place.
    corner.addListener('drag', (event: google.maps.MapMouseEvent) => {
      if (event.latLng) {
        state.polygon?.getPath().setAt(index, event.latLng)
      }
    })
    corner.addListener('dragend', (event: google.maps.MapMouseEvent) => {
      const { latLng } = event
      if (latLng) {
        state.onChange(state.points.map((old, at) => (at === index ? toPoint(latLng) : old)))
      }
    })
    state.corners.push(corner)
  })
}

function clearShape(state: PickerState): void {
  state.corners.splice(0).forEach((corner) => corner.setMap(null))
  state.polygon?.setMap(null)
  state.polygon = null
}

function showPlace(state: PickerState, view: PickedPoint, zoom: number): void {
  state.map?.setCenter(toLatLng(view))
  state.map?.setZoom(zoom)
}

export function ShareZonePickerMap({
  apiKey,
  points,
  initialView,
  onChange,
  hasStandingConsent,
  onGrantStandingConsent,
}: ShareZonePickerMapProps) {
  const { t } = useTranslation(['share', 'device'])
  const containerRef = useRef<HTMLDivElement | null>(null)
  const [hasConsented, setHasConsented] = useState<boolean>(hasStandingConsent)
  const [isReady, setIsReady] = useState<boolean>(false)
  const [loadError, setLoadError] = useState<string | null>(null)

  const state = useMemo<PickerState>(
    () => ({ map: null, polygon: null, corners: [], points, onChange }),
    // Created once; the effect below keeps the mutable fields current.
    // eslint-disable-next-line react-hooks/exhaustive-deps
    [],
  )

  useEffect(() => updateProps(state, points, onChange), [state, points, onChange])

  // Load the API and create the map, once consent is given.
  useEffect(() => {
    if (!apiKey || !hasConsented) {
      return
    }

    let canceled = false

    loadGoogleMaps(apiKey)
      .then(() => {
        if (!canceled && containerRef.current) {
          createMap(state, containerRef.current, DEFAULT_VIEW)
          setIsReady(true)
        }
      })
      .catch((error: Error) => {
        if (!canceled) {
          setLoadError(error.message)
        }
      })

    return () => {
      canceled = true
    }
  }, [apiKey, hasConsented, state])

  // The car's position may arrive after the map does. Never once there is a
  // shape: the map must not jump away from what is being drawn.
  useEffect(() => {
    if (isReady && initialView !== null && state.points.length === 0) {
      showPlace(state, initialView, DEFAULT_ZOOM)
    }
  }, [isReady, state, initialView])

  const cornerTitle: string = t('share:zone.corner')
  useEffect(() => {
    if (isReady) {
      syncShape(state, points, cornerTitle)
    }
  }, [isReady, state, points, cornerTitle])

  // Tear the overlays down with the component.
  useEffect(() => () => clearShape(state), [state])

  if (!hasConsented) {
    return (
      <div className="map-frame location-picker-frame">
        <MapsConsentPrompt
          onOnce={() => setHasConsented(true)}
          onAlways={() => {
            // As on the Map tab: the map loads now whatever happens to the save.
            onGrantStandingConsent()
            setHasConsented(true)
          }}
          consentScope="account"
        />
      </div>
    )
  }

  if (loadError !== null) {
    return (
      <div className="map-frame location-picker-frame">
        <div className="map-placeholder">
          <p>{t('device:map.loadFailed', { error: loadError })}</p>
        </div>
      </div>
    )
  }

  return (
    <>
      <PlaceSearchBox
        apiKey={apiKey}
        getLocationBias={() => state.map?.getBounds() ?? null}
        onPick={(place: PickedPoint) => showPlace(state, place, PLACE_ZOOM)}
        disabled={!isReady}
      />
      <div className="map-frame location-picker-frame">
        <div className="map-canvas location-picker-map" ref={containerRef} aria-label={t('share:zone.mapLabel')} />
      </div>
    </>
  )
}

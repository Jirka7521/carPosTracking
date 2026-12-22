// ---------------------------------------------------------------------------
// API client — every call to the backend goes through this file.
//
// Responsibilities:
//   * Build request URLs under the same-origin /api path.
//   * Send the session cookie and the CSRF token that guards it.
//   * Parse JSON responses and turn HTTP errors into ApiError so the UI can
//     surface them as user-friendly messages.
//
// What this file deliberately does NOT do any more: store a token. The session
// is an HttpOnly cookie set by the API, unreadable from JavaScript, so there is
// nothing here for an XSS bug to steal. The trade-off is that the browser sends
// it automatically — including on a request some other site triggered — which is
// what the CSRF token below exists to prevent.
//
// All response/request types live in `./apiTypes.ts` so they can be imported
// from anywhere without dragging the network code in too.
// ---------------------------------------------------------------------------

import type {
  AccessDto,
  AccessInvitationCreateRequestDto,
  AccessInvitationCreatedDto,
  AccessInvitationDto,
  AccessInvitationPreviewDto,
  AccountErasureResultDto,
  AccessUpdateRequestDto,
  AckKeyImportedDto,
  AuthResponseDto,
  BluetoothDeviceUpdateRequestDto,
  BluetoothOverviewDto,
  BluetoothPairingConfirmRequestDto,
  BluetoothPairingDto,
  BluetoothPairingSelectRequestDto,
  ChangePasswordRequestDto,
  DeviceAliasUpdateRequestDto,
  DeviceConfigStateDto,
  DeviceConfigUpdateRequestDto,
  DeviceConfigVersionDto,
  DeviceCreateRequestDto,
  DeviceCreatedDto,
  DeviceDto,
  DeviceEventDto,
  DeviceEventSeverity,
  DeviceProvisioningDto,
  DeviceReportIntervalDto,
  DeviceScheduleStateDto,
  ImportAckKeyRequestDto,
  JourneyDto,
  JourneyListDto,
  JourneySaveRequestDto,
  JourneySummaryDto,
  LocationRuleDto,
  LocationRulePreviewDto,
  LocationRuleSaveRequestDto,
  MapsConsentDto,
  MapsConsentGrantRequestDto,
  PositionDto,
  PositionErasureResultDto,
  PrivacyPolicyDto,
  SaveConfigProfileRequestDto,
  SaveScheduleRuleRequestDto,
  ShareLinkCreateRequestDto,
  ShareLinkCreatedDto,
  ShareLinkDto,
  ShareLinkUpdateRequestDto,
  ShareSessionDto,
  SharedViewDto,
  TripAssignRequestDto,
  TripAssignResultDto,
  TripPageDto,
  TripRangeSummaryDto,
  TripRenameRequestDto,
  TripSettingsDto,
  TripSettingsUpdateRequestDto,
  TripSummaryDto,
  UpdateDeviceScheduleRequestDto,
  UserProfileDto,
  UserUpdateRequestDto,
} from './apiTypes'
import { API_BASE_PATH } from './runtimeConfig'

// Must match AuthCookieOptions on the server. This cookie is readable on purpose
// (it is not a credential); the session cookie beside it is not.
const CSRF_COOKIE_NAME = 'carpos_csrf'
const CSRF_HEADER_NAME = 'X-CSRF-Token'

// Dispatched on `window` whenever the API answers 401. AuthContext listens for
// it and drops the cached user, so an expired session logs the UI out instead of
// leaving it stuck on a page that cannot load anything.
export const SESSION_EXPIRED_EVENT = 'carpos:session-expired'

// Typed error thrown by every API call so callers can branch on `status`
// (e.g. 403 -> "not allowed", 409 -> "already exists") instead of parsing
// message strings.
//
// `code` is the API's stable name for the failure (ProblemDetails `code`, see
// API/CarPosAPI/Services/Common/ErrorCodes.cs) and `params` the values its
// message mentions. utils/errors.ts translates the pair; `message` stays the
// server's English sentence, for logs and as the last resort.
export class ApiError extends Error {
  public readonly status: number
  public readonly body: unknown
  public readonly code: string | null
  public readonly params: Record<string, unknown>

  public constructor(status: number, message: string, body: unknown) {
    super(message)
    this.name = 'ApiError'
    this.status = status
    this.body = body
    this.code = readErrorCode(status, body)
    this.params = readErrorParams(body)
  }
}

// The code the API sent, or — when the response never reached the API, like a
// network failure or the proxy's own 502 page — one derived from the status, so
// those still get a translated message rather than a generic one.
function readErrorCode(status: number, body: unknown): string | null {
  if (body && typeof body === 'object') {
    const code: unknown = (body as { code?: unknown }).code
    if (typeof code === 'string' && code.length > 0) {
      return code
    }
  }
  if (status === 0) {
    return 'network'
  }
  if (status === 401) {
    return 'unauthorized'
  }
  if (status === 403) {
    return 'forbidden'
  }
  if (status === 404) {
    return 'notFound'
  }
  if (status === 429) {
    return 'tooManyRequests'
  }
  if (status >= 500) {
    return 'serverError'
  }
  return null
}

function readErrorParams(body: unknown): Record<string, unknown> {
  if (body && typeof body === 'object') {
    const params: unknown = (body as { params?: unknown }).params
    if (params && typeof params === 'object' && !Array.isArray(params)) {
      return params as Record<string, unknown>
    }
  }
  return {}
}

// =============================================================================
// Internal request helpers
// =============================================================================

function buildUrl(path: string, query?: Record<string, string | number | boolean | undefined>): string {
  // Relative to the document origin — the app and the API are the same origin by
  // construction, so there is no base URL to configure or get wrong.
  const url = new URL(`${API_BASE_PATH}${path}`, window.location.origin)

  if (query) {
    for (const [key, value] of Object.entries(query)) {
      if (value === undefined || value === null) {
        continue
      }
      const stringValue = String(value)
      if (stringValue.length === 0) {
        continue
      }
      url.searchParams.set(key, stringValue)
    }
  }

  return url.toString()
}

// Path segments carry device ids and user ids, so they are escaped rather than
// interpolated raw — the server validates them, but a stray slash here would
// silently address a different endpoint.
function segment(value: string | number): string {
  return encodeURIComponent(String(value))
}

function readCsrfToken(): string | null {
  const match = document.cookie.match(new RegExp(`(?:^|;\\s*)${CSRF_COOKIE_NAME}=([^;]*)`))
  return match ? match[1] : null
}

function buildHeaders(includeJson: boolean, isMutation: boolean): HeadersInit {
  const headers: Record<string, string> = {}

  if (includeJson) {
    headers['Content-Type'] = 'application/json'
  }

  if (isMutation) {
    // Double-submit: echo the readable CSRF cookie back in a header. A
    // cross-site attacker can make the browser send our cookies but cannot read
    // them, so it cannot produce this value.
    const token = readCsrfToken()
    if (token) {
      headers[CSRF_HEADER_NAME] = token
    }
  }

  return headers
}

// Reads the response body trying JSON first, falling back to text. We have to
// peek the content-type because empty bodies (204 No Content) would otherwise
// throw on response.json().
async function readBody(response: Response): Promise<unknown> {
  if (response.status === 204) {
    return null
  }

  const contentType: string = response.headers.get('content-type') ?? ''
  // Errors come back as application/problem+json, successes as application/json,
  // so match on the suffix rather than an exact type.
  if (contentType.includes('json')) {
    try {
      return await response.json()
    } catch {
      return null
    }
  }

  try {
    return await response.text()
  } catch {
    return null
  }
}

// Picks a user-friendly error message out of whatever the server returned. The
// API answers every failure with RFC 7807 ProblemDetails, where `detail` is the
// message written for the end user and `title` is the category.
function extractErrorMessage(status: number, body: unknown): string {
  if (typeof body === 'string' && body.trim().length > 0) {
    return body
  }
  if (body && typeof body === 'object') {
    const maybe = body as { detail?: unknown; title?: unknown; errors?: unknown }

    if (typeof maybe.detail === 'string' && maybe.detail.length > 0) {
      return maybe.detail
    }

    // ValidationProblemDetails from [ApiController]: { errors: { Field: [msg] } }.
    // Showing the first message beats "Invalid request" with no clue which field
    // was wrong.
    if (maybe.errors && typeof maybe.errors === 'object') {
      const messages = Object.values(maybe.errors as Record<string, unknown>)
        .flatMap((value) => (Array.isArray(value) ? value : []))
        .filter((value): value is string => typeof value === 'string')
      if (messages.length > 0) {
        return messages[0]
      }
    }

    if (typeof maybe.title === 'string' && maybe.title.length > 0) {
      return maybe.title
    }
  }
  if (status === 401) {
    return 'Your session has expired. Please sign in again.'
  }
  if (status === 403) {
    return "You don't have permission to do that."
  }
  if (status === 404) {
    return 'The requested item was not found.'
  }
  if (status === 429) {
    return 'Too many attempts. Please wait a moment and try again.'
  }
  if (status >= 500) {
    return 'The server encountered an error. Please try again later.'
  }
  return `Request failed with status ${status}.`
}

async function request<T>(method: string, path: string, options: {
  body?: unknown
  query?: Record<string, string | number | boolean | undefined>
  // Share endpoints set this. A 401 there means "this share link needs its code
  // again", which has nothing to do with the account session — and firing the
  // global event for it would sign out an owner who was merely previewing a link
  // they had just created.
  suppressSessionExpired?: boolean
} = {}): Promise<T> {
  const isMutation: boolean = method !== 'GET' && method !== 'HEAD'

  let response: Response
  try {
    response = await fetch(buildUrl(path, options.query), {
      method: method,
      headers: buildHeaders(options.body !== undefined, isMutation),
      // Same-origin by construction; being explicit documents that this API is
      // cookie-authenticated and must never be pointed at another origin.
      credentials: 'same-origin',
      body: options.body === undefined ? undefined : JSON.stringify(options.body),
    })
  } catch (networkError) {
    // fetch only rejects on network errors (DNS, offline, etc.). Translate
    // these into ApiError(0, …) so callers can treat them uniformly.
    const message: string = networkError instanceof Error
      ? networkError.message
      : 'Network error.'
    throw new ApiError(0, `Could not reach the server: ${message}`, networkError)
  }

  const body: unknown = await readBody(response)

  if (!response.ok) {
    if (response.status === 401 && options.suppressSessionExpired !== true) {
      // Tell the app once, centrally, rather than making every caller recognise
      // an expired session for itself.
      window.dispatchEvent(new CustomEvent(SESSION_EXPIRED_EVENT))
    }
    throw new ApiError(response.status, extractErrorMessage(response.status, body), body)
  }

  return body as T
}

// =============================================================================
// Public API methods
// =============================================================================

// ----- Authentication -----
//
// register and login return the profile only; the session arrives as cookies on
// the same response and is invisible to this code by design.

export async function registerUser(
  email: string,
  password: string,
  firstName: string,
  lastName: string,
  // The privacy-policy version the form actually displayed. The server records
  // it against the account and rejects anything but the current version, so the
  // stored consent is always provably the text this person was shown.
  acceptedPrivacyPolicyVersion: string,
  // The single-use invite code the site's operator handed out. Sign-up is
  // invite-only, so without a usable one the API refuses before anything else.
  inviteCode: string,
): Promise<AuthResponseDto> {
  return request<AuthResponseDto>('POST', '/auth/register', {
    body: { email, password, firstName, lastName, acceptedPrivacyPolicyVersion, inviteCode },
  })
}

export async function loginUser(email: string, password: string): Promise<AuthResponseDto> {
  return request<AuthResponseDto>('POST', '/auth/login', {
    body: { email, password },
  })
}

// Expires the session cookies server-side. There is nothing to clear locally.
export async function logoutUser(): Promise<void> {
  await request<null>('POST', '/auth/logout')
}

// The session probe: an HttpOnly cookie cannot be inspected from JavaScript, so
// "am I signed in?" is a question only the server can answer.
export async function fetchMyProfile(): Promise<UserProfileDto> {
  return request<UserProfileDto>('GET', '/me')
}

// ----- Users -----
//
// There is no user search: sharing works by invitation link, so the dashboard
// never needs to look anybody up. The by-id lookup below answers only for people
// the caller already shares a device with — which, since every grant comes from
// an accepted invitation, means people who agreed to it.

export async function fetchUserById(userId: number): Promise<UserProfileDto> {
  return request<UserProfileDto>('GET', `/users/${segment(userId)}`)
}

// Update the authenticated user's own first/last name. Both fields are
// optional; omit a field to leave it unchanged.
export async function updateUserProfile(userId: number, payload: UserUpdateRequestDto): Promise<UserProfileDto> {
  return request<UserProfileDto>('PUT', `/users/${segment(userId)}`, { body: payload })
}

// Change the authenticated user's password. Requires the current password as
// proof of identity. The server returns 204 No Content on success.
export async function changePassword(userId: number, payload: ChangePasswordRequestDto): Promise<void> {
  await request<null>('PUT', `/users/${segment(userId)}/password`, { body: payload })
}

// ----- Devices -----
//
// Devices are addressed by their MQTT device id (e.g. "GNSS01") — the same
// string the firmware publishes under. fetchMyDevices is the API-level filter
// that decides which devices the current user can see; there is no client-side
// filtering to bypass.

export async function fetchMyDevices(): Promise<DeviceDto[]> {
  return request<DeviceDto[]>('GET', '/me/devices')
}

// Registers a device and returns it together with the provisioning block
// (public key, fingerprint, Config.h snippet) needed to flash the firmware.
export async function createDevice(payload: DeviceCreateRequestDto): Promise<DeviceCreatedDto> {
  return request<DeviceCreatedDto>('POST', '/devices', { body: payload })
}

// Soft-delete (deactivate) a device. The API enforces CanDelete on the caller;
// the FE additionally hides the button when the permission is missing.
export async function deleteDevice(deviceId: string): Promise<void> {
  await request<null>('DELETE', `/devices/${segment(deviceId)}`)
}

// Re-reads the firmware configuration for an already-registered device — a
// complete Config.h with the secrets left blank. Requires CanModifySettings.
// Contains the receiver public key only; its private half never leaves the
// server, and the device's ack private key never reaches it in the first place.
export async function fetchDeviceProvisioning(deviceId: string): Promise<DeviceProvisioningDto> {
  return request<DeviceProvisioningDto>('GET', `/devices/${segment(deviceId)}/provisioning`)
}

// Stores the PUBLIC half of an ack key pair generated in this browser, replacing
// whatever the device had before. Requires CanModifySettings.
//
// Call this ONLY after the operator has saved the Config.h carrying the matching
// private key: from the moment it lands the API seals every delivery ack to this
// key, so a device still running the old one stops confirming deliveries until it
// is re-flashed. The API cannot enforce that ordering — it has no way to know
// whether the file was kept — so the panel does.
export async function importDeviceAckKey(
  deviceId: string,
  ackPublicKeyPem: string,
): Promise<AckKeyImportedDto> {
  const payload: ImportAckKeyRequestDto = { ackPublicKeyPem }
  return request<AckKeyImportedDto>('POST', `/devices/${segment(deviceId)}/ack-key`, {
    body: payload,
  })
}

// Set or clear the caller's personal display name for a device. Any user with
// read access may call this — the alias is private to them. Passing an empty
// string removes it.
export async function updateDeviceAlias(deviceId: string, alias: string): Promise<void> {
  const payload: DeviceAliasUpdateRequestDto = { alias }
  await request<null>('PUT', `/me/devices/${segment(deviceId)}/alias`, { body: payload })
}

// ----- Device config -----
//
// The remote settings a device runs on. All four require CanModifySettings —
// including the reads, because the panel exposes operational tuning a read-only
// viewer has no use for (the same rule as the provisioning block above).
//
// The API is the source of truth: saving publishes the new revision to the
// broker retained, and the device adopts it on its next connect. Nothing here
// talks to a device directly.

export async function fetchDeviceConfig(deviceId: string): Promise<DeviceConfigStateDto> {
  return request<DeviceConfigStateDto>('GET', `/devices/${segment(deviceId)}/config`)
}

// How often the device should be reporting right now, for the map's overdue pin.
// Unlike the settings themselves, any viewer of the device may read this.
export async function fetchReportInterval(deviceId: string): Promise<DeviceReportIntervalDto> {
  return request<DeviceReportIntervalDto>('GET', `/devices/${segment(deviceId)}/report-interval`)
}

// Past revisions, newest first. The server clamps `limit` to its own ceiling, so
// an over-large value is answered rather than rejected.
export async function fetchDeviceConfigHistory(
  deviceId: string,
  limit?: number,
): Promise<DeviceConfigVersionDto[]> {
  return request<DeviceConfigVersionDto[]>('GET', `/devices/${segment(deviceId)}/config/history`, {
    query: { limit: limit },
  })
}

// A full replacement, not a patch — every field must be sent. Returns the new
// state (including the bumped version), so the caller does not need to re-read.
// Submitting the values already in force creates no revision and returns the
// existing state unchanged.
export async function updateDeviceConfig(
  deviceId: string,
  payload: DeviceConfigUpdateRequestDto,
): Promise<DeviceConfigStateDto> {
  return request<DeviceConfigStateDto>('PUT', `/devices/${segment(deviceId)}/config`, {
    body: payload,
  })
}

// Re-publish the current revision without creating a new one. Answers 503 when
// the API cannot reach the broker, which surfaces as an ApiError like any other
// failure — the stored settings are untouched either way.
export async function republishDeviceConfig(deviceId: string): Promise<void> {
  await request<null>('POST', `/devices/${segment(deviceId)}/config/republish`)
}

// ----- Device settings schedule -----
//
// Profiles and the weekly windows that select them. Gated on CanModifySettings
// like the settings above, reads included.
//
// EVERY mutation answers with the whole recomputed state, so nothing here needs
// a follow-up read: adding a rule moves the next switch, retuning a profile can
// change what is in force this second, and a client that re-fetched would always
// render a stale answer in between.
//
// All times on this contract are UTC minutes — see utils/schedule.ts, which owns
// the conversion to and from the reader's clock.

export async function fetchDeviceSchedule(deviceId: string): Promise<DeviceScheduleStateDto> {
  return request<DeviceScheduleStateDto>('GET', `/devices/${segment(deviceId)}/schedule`)
}

// Turns the schedule on or off and names the fallback profile. Enabling without
// a fallback is refused (400): every hour no rule covers would be undefined.
export async function updateDeviceSchedule(
  deviceId: string,
  payload: UpdateDeviceScheduleRequestDto,
): Promise<DeviceScheduleStateDto> {
  return request<DeviceScheduleStateDto>('PUT', `/devices/${segment(deviceId)}/schedule`, {
    body: payload,
  })
}

export async function createConfigProfile(
  deviceId: string,
  payload: SaveConfigProfileRequestDto,
): Promise<DeviceScheduleStateDto> {
  return request<DeviceScheduleStateDto>('POST', `/devices/${segment(deviceId)}/schedule/profiles`, {
    body: payload,
  })
}

// A full replacement. If this profile is the one currently in force the device
// is retuned immediately rather than at the next boundary.
export async function updateConfigProfile(
  deviceId: string,
  profileId: string,
  payload: SaveConfigProfileRequestDto,
): Promise<DeviceScheduleStateDto> {
  return request<DeviceScheduleStateDto>(
    'PUT',
    `/devices/${segment(deviceId)}/schedule/profiles/${segment(profileId)}`,
    { body: payload },
  )
}

// Answers 409 while a rule or the fallback still points at it, with a message
// naming how many — surfaced as an ApiError like any other failure.
export async function deleteConfigProfile(
  deviceId: string,
  profileId: string,
): Promise<DeviceScheduleStateDto> {
  return request<DeviceScheduleStateDto>(
    'DELETE',
    `/devices/${segment(deviceId)}/schedule/profiles/${segment(profileId)}`,
  )
}

export async function createScheduleRule(
  deviceId: string,
  payload: SaveScheduleRuleRequestDto,
): Promise<DeviceScheduleStateDto> {
  return request<DeviceScheduleStateDto>('POST', `/devices/${segment(deviceId)}/schedule/rules`, {
    body: payload,
  })
}

export async function updateScheduleRule(
  deviceId: string,
  ruleId: string,
  payload: SaveScheduleRuleRequestDto,
): Promise<DeviceScheduleStateDto> {
  return request<DeviceScheduleStateDto>(
    'PUT',
    `/devices/${segment(deviceId)}/schedule/rules/${segment(ruleId)}`,
    { body: payload },
  )
}

export async function deleteScheduleRule(
  deviceId: string,
  ruleId: string,
): Promise<DeviceScheduleStateDto> {
  return request<DeviceScheduleStateDto>(
    'DELETE',
    `/devices/${segment(deviceId)}/schedule/rules/${segment(ruleId)}`,
  )
}

// Ends a manual override early and reapplies what the schedule says — the
// "Resume schedule now" button. Harmless when there is no override.
export async function resumeDeviceSchedule(deviceId: string): Promise<DeviceScheduleStateDto> {
  return request<DeviceScheduleStateDto>('POST', `/devices/${segment(deviceId)}/schedule/resume`)
}

// ----- Positions -----

export async function fetchPositions(
  deviceId: string,
  from?: string,
  to?: string,
): Promise<PositionDto[]> {
  return request<PositionDto[]>('GET', '/positions', {
    query: { deviceId, from, to },
  })
}

// ----- Device events (connection history) -----

// Filters for the Events tab. Every one is optional; the API answers newest
// first and caps the page itself (default 200, max 1000).
export type DeviceEventQuery = {
  from?: string
  to?: string
  // That severity and worse — 'alert' means alerts and errors.
  minSeverity?: DeviceEventSeverity
  limit?: number
}

export async function fetchDeviceEvents(
  deviceId: string,
  query: DeviceEventQuery = {},
): Promise<DeviceEventDto[]> {
  return request<DeviceEventDto[]>('GET', `/devices/${segment(deviceId)}/events`, {
    query: { from: query.from, to: query.to, minSeverity: query.minSeverity, limit: query.limit },
  })
}

// ----- Trips and journeys -----
//
// The server detects trips and keeps only each one's start and end time; the
// figures in a TripSummaryDto are rebuilt from the positions for every answer,
// and its journey is decided by the database. Reading needs any
// grant; organising (journeys, moves, names) needs CanModifySettings.

// Which trips a list page holds: every trip, the ones in no journey, or the ones
// directly in one journey (not its sub-journeys).
export type TripListFilter = 'all' | 'none' | string

export type TripListQuery = {
  journey: TripListFilter
  // A previous page's nextCursor: the next page holds the trips that started
  // before it. Omitted for the newest page.
  before?: string
  limit?: number
}

export async function fetchTrips(deviceId: string, query: TripListQuery): Promise<TripPageDto> {
  return request<TripPageDto>('GET', `/devices/${segment(deviceId)}/trips`, {
    query: { journey: query.journey, before: query.before, limit: query.limit },
  })
}

// One trip, with its statistics always computed — what a list row whose
// statsPending was true is filled in from.
export async function fetchTrip(deviceId: string, tripId: number): Promise<TripSummaryDto> {
  return request<TripSummaryDto>('GET', `/devices/${segment(deviceId)}/trips/${segment(tripId)}`)
}

// An empty name clears it.
export async function renameTrip(deviceId: string, tripId: number, name: string): Promise<void> {
  const body: TripRenameRequestDto = { name }
  await request<null>('PUT', `/devices/${segment(deviceId)}/trips/${segment(tripId)}`, { body })
}

// Pins trips to a journey (journeyId null: to no journey), or hands them back to
// the journeys' date ranges with `automatic: true`.
export async function assignTrips(
  deviceId: string,
  payload: TripAssignRequestDto,
): Promise<TripAssignResultDto> {
  return request<TripAssignResultDto>('POST', `/devices/${segment(deviceId)}/trips/assign`, {
    body: payload,
  })
}

// The journey dialog's preview: the trips that start in [from, to), and how many
// of them were placed by hand somewhere other than `journeyId` (the journey being
// edited, or none for a new one).
export async function fetchTripRangeSummary(
  deviceId: string,
  from: string,
  to: string,
  journeyId?: string,
): Promise<TripRangeSummaryDto> {
  return request<TripRangeSummaryDto>('GET', `/devices/${segment(deviceId)}/trips/summary`, {
    query: { from, to, journeyId },
  })
}

// Every journey of the device, flat — the tree is built from parentId.
export async function fetchJourneys(deviceId: string): Promise<JourneyListDto> {
  return request<JourneyListDto>('GET', `/devices/${segment(deviceId)}/journeys`)
}

// A journey's totals, sub-journeys included. Computed on request, so it is asked
// for only once the journey is open, after its list.
export async function fetchJourneySummary(
  deviceId: string,
  journeyId: string,
): Promise<JourneySummaryDto> {
  return request<JourneySummaryDto>(
    'GET',
    `/devices/${segment(deviceId)}/journeys/${segment(journeyId)}/summary`,
  )
}

export async function createJourney(
  deviceId: string,
  payload: JourneySaveRequestDto,
): Promise<JourneyDto> {
  return request<JourneyDto>('POST', `/devices/${segment(deviceId)}/journeys`, { body: payload })
}

export async function updateJourney(
  deviceId: string,
  journeyId: string,
  payload: JourneySaveRequestDto,
): Promise<JourneyDto> {
  return request<JourneyDto>(
    'PUT',
    `/devices/${segment(deviceId)}/journeys/${segment(journeyId)}`,
    { body: payload },
  )
}

// Deletes a journey and moves what it held up one level: its sub-journeys to its
// parent, its trips pinned to the parent (out of every journey at the top).
// Trips themselves are never deleted.
export async function deleteJourney(deviceId: string, journeyId: string): Promise<void> {
  await request<null>('DELETE', `/devices/${segment(deviceId)}/journeys/${segment(journeyId)}`)
}

// ----- Location rules -----
//
// A rule puts every trip that starts or ends within a circle into a journey,
// from a valid-from day until it is ended — live, like a journey's dates, so it
// reaches back to older trips and forward to late-arriving ones. Rules are never
// deleted: ending one keeps the trips it placed and leaves it as history.

// Every rule of the device: in force first, then ended ones, with trip counts.
export async function fetchLocationRules(deviceId: string): Promise<LocationRuleDto[]> {
  return request<LocationRuleDto[]>('GET', `/devices/${segment(deviceId)}/location-rules`)
}

export type LocationRulePreviewQuery = {
  latitude: number
  longitude: number
  radiusMeters: number
  matchStart: boolean
  matchEnd: boolean
  validFrom: string
  // The rule being edited, so its own trips do not count as another rule's.
  excludeRuleId?: string
}

// What a rule drawn so far would catch — counted, and the matched starts and
// ends as points for the map — computed by the database.
export async function previewLocationRule(
  deviceId: string,
  query: LocationRulePreviewQuery,
): Promise<LocationRulePreviewDto> {
  return request<LocationRulePreviewDto>('GET', `/devices/${segment(deviceId)}/location-rules/preview`, {
    query: {
      latitude: query.latitude,
      longitude: query.longitude,
      radiusMeters: query.radiusMeters,
      matchStart: query.matchStart,
      matchEnd: query.matchEnd,
      validFrom: query.validFrom,
      excludeRuleId: query.excludeRuleId,
    },
  })
}

export async function createLocationRule(
  deviceId: string,
  payload: LocationRuleSaveRequestDto,
): Promise<LocationRuleDto> {
  return request<LocationRuleDto>('POST', `/devices/${segment(deviceId)}/location-rules`, { body: payload })
}

// Only while the rule is in force; the change applies to past trips too.
export async function updateLocationRule(
  deviceId: string,
  ruleId: string,
  payload: LocationRuleSaveRequestDto,
): Promise<LocationRuleDto> {
  return request<LocationRuleDto>(
    'PUT',
    `/devices/${segment(deviceId)}/location-rules/${segment(ruleId)}`,
    { body: payload },
  )
}

// Ends a rule now. The trips it placed so far stay in its journey.
export async function endLocationRule(deviceId: string, ruleId: string): Promise<LocationRuleDto> {
  return request<LocationRuleDto>(
    'POST',
    `/devices/${segment(deviceId)}/location-rules/${segment(ruleId)}/end`,
  )
}

// The thresholds trip detection uses for this device — server-side only; the
// tracker never sees them. Readable with any grant.
export async function fetchTripSettings(deviceId: string): Promise<TripSettingsDto> {
  return request<TripSettingsDto>('GET', `/devices/${segment(deviceId)}/trip-settings`)
}

// Changing them recomputes every trip of the device in the background; trips
// keep their names and journeys where they still exist afterwards.
export async function updateTripSettings(
  deviceId: string,
  payload: TripSettingsUpdateRequestDto,
): Promise<TripSettingsDto> {
  return request<TripSettingsDto>('PUT', `/devices/${segment(deviceId)}/trip-settings`, {
    body: payload,
  })
}

// ----- Access grants -----

export async function fetchAccessGrantsForDevice(deviceId: string): Promise<AccessDto[]> {
  return request<AccessDto[]>('GET', '/access', { query: { deviceId } })
}

export async function updateAccessGrant(
  accessId: number,
  payload: AccessUpdateRequestDto,
): Promise<AccessDto> {
  return request<AccessDto>('PUT', `/access/${segment(accessId)}`, { body: payload })
}

// `removeBluetoothDevices` also removes the known Bluetooth devices that person
// added to the tracker; otherwise they stay.
export async function revokeAccessGrant(
  accessId: number,
  removeBluetoothDevices: boolean,
): Promise<void> {
  await request<null>('DELETE', `/access/${segment(accessId)}`, {
    query: { removeBluetoothDevices: removeBluetoothDevices ? true : undefined },
  })
}

// ----- Access invitations -----
//
// The only way another account gains access to a device: a single-use link the
// sharer sends however they like, and the recipient accepts. The token travels in
// request bodies, never in an API URL, so it stays out of access logs.

export async function createAccessInvitation(
  payload: AccessInvitationCreateRequestDto,
): Promise<AccessInvitationCreatedDto> {
  return request<AccessInvitationCreatedDto>('POST', '/access/invitations', { body: payload })
}

export async function fetchAccessInvitations(deviceId: string): Promise<AccessInvitationDto[]> {
  return request<AccessInvitationDto[]>('GET', '/access/invitations', { query: { deviceId } })
}

export async function withdrawAccessInvitation(invitationId: string): Promise<void> {
  await request<null>('DELETE', `/access/invitations/${segment(invitationId)}`)
}

export async function previewAccessInvitation(token: string): Promise<AccessInvitationPreviewDto> {
  return request<AccessInvitationPreviewDto>('POST', '/access/invitations/preview', { body: { token } })
}

export async function acceptAccessInvitation(token: string): Promise<AccessDto> {
  return request<AccessDto>('POST', '/access/invitations/accept', { body: { token } })
}

export async function declineAccessInvitation(token: string): Promise<void> {
  await request<null>('POST', '/access/invitations/decline', { body: { token } })
}

// ----- Privacy and data-subject rights (GDPR) -----

// The policy version currently in force. Public: the registration form has to
// show the acknowledgement before anybody has an account.
export async function fetchPrivacyPolicy(): Promise<PrivacyPolicyDto> {
  return request<PrivacyPolicyDto>('GET', '/privacy/policy')
}

// Downloads everything the system holds about the signed-in user (GDPR Art. 15
// and 20).
//
// Deliberately NOT routed through request(): a complete position history can be
// tens of megabytes, and request() parses the whole body into an object before
// returning it. Here the response is handed to the browser as a blob and saved,
// so the JSON is never materialised as a JavaScript value. Errors are still
// translated into ApiError so callers behave the same as everywhere else.
export async function exportMyData(): Promise<{ fileName: string; blob: Blob }> {
  let response: Response
  try {
    response = await fetch(buildUrl('/me/export'), {
      method: 'GET',
      headers: buildHeaders(false, false),
      credentials: 'same-origin',
    })
  } catch (networkError) {
    const message: string = networkError instanceof Error ? networkError.message : 'Network error.'
    throw new ApiError(0, `Could not reach the server: ${message}`, networkError)
  }

  if (!response.ok) {
    if (response.status === 401) {
      window.dispatchEvent(new CustomEvent(SESSION_EXPIRED_EVENT))
    }
    const errorBody: unknown = await readBody(response)
    throw new ApiError(response.status, extractErrorMessage(response.status, errorBody), errorBody)
  }

  return {
    fileName: fileNameFromContentDisposition(response.headers.get('content-disposition')),
    blob: await response.blob(),
  }
}

// The signed-in user's standing agreement to load the Google map. Stored on the
// account, so one "Always load maps" covers every browser they sign in on.
export async function fetchMapsConsent(): Promise<MapsConsentDto> {
  return request<MapsConsentDto>('GET', '/me/maps-consent')
}

export async function grantMapsConsent(version: string): Promise<MapsConsentDto> {
  const body: MapsConsentGrantRequestDto = { version }
  return request<MapsConsentDto>('PUT', '/me/maps-consent', { body })
}

// Withdrawal (GDPR Art. 7(3)). 204 whether or not there was anything to withdraw.
export async function revokeMapsConsent(): Promise<void> {
  await request<null>('DELETE', '/me/maps-consent')
}

// Permanently erases the signed-in user's account (GDPR Art. 17). The session
// cookies are expired by the same response, so the caller should treat the user
// as signed out afterwards.
export async function deleteMyAccount(password: string): Promise<AccountErasureResultDto> {
  return request<AccountErasureResultDto>('DELETE', '/me', {
    body: { password },
  })
}

// ----- Position erasure -----

// Permanently deletes a device's stored positions. Requires CanDelete on the
// device. Unlike deleting a device — a soft delete, precisely so the history
// survives — this destroys rows.
export async function erasePositions(
  deviceId: string,
  from?: string,
  to?: string,
): Promise<PositionErasureResultDto> {
  return request<PositionErasureResultDto>('DELETE', `/devices/${segment(deviceId)}/positions`, {
    query: { from, to },
  })
}

// Pulls the server's suggested filename out of a Content-Disposition header,
// falling back to a sensible one. The header is the only place the server names
// the file, and a download with a generated blob name is a download the user
// cannot find again.
function fileNameFromContentDisposition(header: string | null): string {
  const fallback: string = 'carpos-export.json'

  if (!header) {
    return fallback
  }

  const match = /filename="?([^";]+)"?/i.exec(header)

  return match?.[1] ?? fallback
}

// ----- Temporary share links: the creator's side -----

// Lists every share link on a device, live and dead. Requires CanShare. The
// response never carries a link's secrets — there is no endpoint that can
// produce them for an existing link, by construction rather than by policy.
export async function fetchShareLinks(deviceId: string): Promise<ShareLinkDto[]> {
  return request<ShareLinkDto[]>('GET', '/shares', {
    query: { deviceId },
  })
}

// Mints a share link. The response is the only time the link and its code exist
// outside the creator's screen, so a caller that discards it has discarded the
// share.
export async function createShareLink(
  payload: ShareLinkCreateRequestDto,
): Promise<ShareLinkCreatedDto> {
  return request<ShareLinkCreatedDto>('POST', '/shares', { body: payload })
}

// Revokes a share link. Takes effect on the visitor's very next request: the
// server re-reads the row rather than trusting the token it issued.
export async function revokeShareLink(shareId: string): Promise<void> {
  await request<void>('DELETE', `/shares/${segment(shareId)}`)
}

// ----- Temporary share links: the visitor's side -----
//
// All three suppress the session-expired event. A 401 here means "this share
// needs its code again" and has nothing to do with an account session; firing
// the global event would sign out an owner previewing their own link.

// Opens a share link with its code. The token goes in the body, never the URL:
// it is already in the address of the page the visitor loaded, where the
// deployment's access log redacts it, and an API path has no such rule.
export async function redeemShareLink(
  token: string,
  passphrase: string,
): Promise<ShareSessionDto> {
  return request<ShareSessionDto>('POST', '/shares/redeem', {
    body: { token, passphrase },
    suppressSessionExpired: true,
  })
}

// Reads the share and its fixes. Both bounds are clamped to the share's window
// server-side, and ignored entirely for a latest-only share.
export async function fetchSharedView(
  from?: string,
  to?: string,
): Promise<SharedViewDto> {
  return request<SharedViewDto>('GET', '/shares/view', {
    query: { from, to },
    suppressSessionExpired: true,
  })
}

// Clears the share cookie. Deliberately tolerant: "let go of whatever I am
// holding" must work even when what is held is expired or malformed, which is
// exactly when somebody wants it to.
export async function leaveShare(): Promise<void> {
  await request<void>('POST', '/shares/leave', { suppressSessionExpired: true })
}

// Changes an existing link's window, label, scope and telemetry flags. The link
// and its code are untouched, so whoever already holds them keeps working
// access — which is why widening the window is a real disclosure decision and
// not a settings tweak. A revoked link answers 409; revocation stays revoked.
export async function updateShareLink(
  shareId: string,
  payload: ShareLinkUpdateRequestDto,
): Promise<ShareLinkDto> {
  return request<ShareLinkDto>('PUT', `/shares/${segment(shareId)}`, { body: payload })
}

// Mints a fresh link and code for an existing share, keeping its window, scope,
// label and redeem history.
//
// This is the only answer to "show me the link again": the verifier is stored as
// a SHA-256 digest and the code as a PBKDF2 hash, so the originals do not exist
// anywhere to be shown. The trade is that the PREVIOUS link and code stop working
// immediately — anyone already using the share loses access until they are sent
// the new pair.
export async function reissueShareLink(shareId: string): Promise<ShareLinkCreatedDto> {
  return request<ShareLinkCreatedDto>('POST', `/shares/${segment(shareId)}/reissue`)
}

// ----- Known Bluetooth devices -----
//
// The list is the API's; the pairing behind it lives in the tracker, which is
// told about each change when it is next connected.

export async function fetchBluetoothOverview(deviceId: string): Promise<BluetoothOverviewDto> {
  return request<BluetoothOverviewDto>('GET', `/devices/${segment(deviceId)}/bluetooth`)
}

// For a tracker registered before the feature: makes the key its commands are
// signed with. The firmware then has to be flashed with the public half.
export async function createBluetoothCommandKey(deviceId: string): Promise<BluetoothOverviewDto> {
  return request<BluetoothOverviewDto>('POST', `/devices/${segment(deviceId)}/bluetooth/command-key`)
}

export async function updateBluetoothDevice(
  deviceId: string,
  id: string,
  payload: BluetoothDeviceUpdateRequestDto,
): Promise<void> {
  await request<null>('PUT', `/devices/${segment(deviceId)}/bluetooth/${segment(id)}`, { body: payload })
}

export async function removeBluetoothDevice(deviceId: string, id: string): Promise<void> {
  await request<null>('DELETE', `/devices/${segment(deviceId)}/bluetooth/${segment(id)}`)
}

export async function fetchBluetoothPairing(deviceId: string): Promise<BluetoothPairingDto> {
  return request<BluetoothPairingDto>('GET', `/devices/${segment(deviceId)}/bluetooth/pairing`)
}

export async function startBluetoothPairing(deviceId: string): Promise<BluetoothPairingDto> {
  return request<BluetoothPairingDto>('POST', `/devices/${segment(deviceId)}/bluetooth/pairing`)
}

export async function selectBluetoothCandidate(
  deviceId: string,
  payload: BluetoothPairingSelectRequestDto,
): Promise<BluetoothPairingDto> {
  return request<BluetoothPairingDto>('POST', `/devices/${segment(deviceId)}/bluetooth/pairing/select`, {
    body: payload,
  })
}

export async function confirmBluetoothCode(
  deviceId: string,
  payload: BluetoothPairingConfirmRequestDto,
): Promise<BluetoothPairingDto> {
  return request<BluetoothPairingDto>('POST', `/devices/${segment(deviceId)}/bluetooth/pairing/confirm`, {
    body: payload,
  })
}

export async function cancelBluetoothPairing(deviceId: string): Promise<void> {
  await request<null>('DELETE', `/devices/${segment(deviceId)}/bluetooth/pairing`)
}

// ---------------------------------------------------------------------------
// Wire-format DTOs that mirror the API response/request shapes. Keeping them
// in their own file (separate from the network code) means UI components can
// import the types without pulling in fetch logic.
//
// Devices are keyed by `deviceId` — the MQTT identity the firmware publishes
// under, e.g. "GNSS01". That string is the device's identity everywhere: in the
// URL, in the broker topic, and in the payloads the tracker encrypts. The API's
// internal row Guid is deliberately not exposed; one thing should have one id.
//
// The permission model is four boolean flags on a single Access row per
// (user, device). There is no separate access-level lookup; granting access
// just sets the flags. The API enforces:
//   * CanRead is always true on any active grant
//   * CanShare implies CanModifySettings
// ---------------------------------------------------------------------------

export type UserProfileDto = {
  id: number
  email: string
  firstName: string
  lastName: string
}

// Response of POST /api/auth/register and /login. There is no token field: the
// session is delivered as an HttpOnly cookie that JavaScript cannot read.
export type AuthResponseDto = {
  user: UserProfileDto
}

export type DevicePermissionsDto = {
  canRead: boolean
  canDelete: boolean
  canShare: boolean
  canModifySettings: boolean
}

// How many parties can currently see one device, as shown by the AccessCountBadge
// next to the battery and status pills.
//
// Counts, never identities: the API hands this to everybody who can see the
// device, including read-only users, so it deliberately carries no names. Who
// those people are is a separate question behind CanShare (GET /api/access and
// GET /api/shares).
export type DeviceAccessCountsDto = {
  // Accounts with an active grant — one per account whatever its capabilities,
  // and including the caller, so this is never below 1.
  people: number
  // Share links that are live right now: not revoked, and inside their window.
  // One per link however many times it has been opened, and revoked, expired and
  // not-yet-started links are excluded — it is a "currently", not a history.
  activeLinks: number
}

// Where a device's most recent fix was — see DeviceDto.lastPosition.
export type DeviceLastPositionDto = {
  latitude: number
  longitude: number
  // When the fix was taken (UTC ISO string).
  fixTime: string
}

export type DeviceDto = {
  // MQTT identity and primary key on the wire.
  deviceId: string
  // The shared, provisioning-time friendly name (visible to everyone with access).
  displayName: string | null
  // The caller's *private* nickname for this device, or null when none is set.
  // Nobody else sees it. Label fallback order: customName → displayName → deviceId.
  customName: string | null
  isActive: boolean
  createdAt: string
  deactivatedAt: string | null
  // When the last accepted fix arrived, or null if the device has never
  // reported. One of two liveness signals — see lastOnlineAt.
  lastSeenAt: string | null
  // Battery state of charge from this device's most recent fix (0–100), or null
  // when it has never reported one. The value 0 is the "charging" sentinel — the
  // UI shows it as charging rather than as a flat battery. Lets the device grid
  // display a battery level without loading positions.
  lastBatteryPct: number | null
  // Where the most recent fix was, or null when the device has never reported.
  // Lets the device grid and the device header show an address (looked up in
  // the browser, only with standing maps consent) without loading positions.
  lastPosition: DeviceLastPositionDto | null
  // When the device last announced a new broker connection, or null when it
  // never has (firmware without status messages). Unlike lastSeenAt it moves even
  // when no fix follows — a tracker in a garage is still online.
  lastOnlineAt: string | null
  // The most recent time the device went offline, and why — or null when it
  // never has. Whether it has since come back is answered by comparing against
  // lastOnlineAt / lastSeenAt; see utils/deviceEvents.ts resolveLinkState.
  lastOfflineEvent: DeviceOfflineEventDto | null
  // Set while the tracker's latest Bluetooth search found none of its known
  // devices — the red alert. The next search that finds one clears it.
  bluetoothAlert: DeviceBluetoothAlertDto | null
  // How many accounts and live share links can see this device right now. Always
  // present, and people is always at least 1.
  accessCounts: DeviceAccessCountsDto
  // What the authenticated caller can do on this device. The API computes this
  // from the caller's active Access row and the FE uses it to hide / disable
  // controls. Every mutation is still re-authorized server-side, so these flags
  // are UX hints, not security.
  permissions: DevicePermissionsDto
}

export type PositionDto = {
  id: number
  deviceId: string
  // The GNSS fix time — when the vehicle was there.
  timestamp: string
  // When the server stored it. Differs from `timestamp` by hours when a device
  // uploads a backlog after being offline.
  receivedAt: string
  latitude: number
  longitude: number
  speedKmph: number
  altitudeMeters: number
  // Battery state of charge at this fix (0–100), or null when the device sent
  // none. The value 0 is the "charging" sentinel.
  batteryPct: number | null
  // Raw instantaneous ADXL345 acceleration at this fix, in g, or null when the
  // device sent none (accelerometer disabled or older firmware).
  accelXG: number | null
  accelYG: number | null
  accelZG: number | null
}

// ---------------------------------------------------------------------------
// Device connection history — GET /api/devices/{deviceId}/events
//
// The tracker says why it goes offline (and the broker says it for the tracker,
// through its Last Will, when it cannot); after a reboot it says why it
// restarted. The API stores each as an event and decides how much it matters.
// ---------------------------------------------------------------------------

// Why a device went offline. 'sleep' is the regular sleep between reports,
// 'sleepNoMotion' a sleep because the car was found parked (motion wake armed).
// 'connectionLost' is the Last Will — published by the broker when a session
// died without a goodbye (crash, power cut, lost link).
export type DeviceOfflineReason =
  | 'sleep'
  | 'sleepNoMotion'
  | 'powerOff'
  | 'batteryLow'
  | 'error'
  | 'connectionLost'

// Why a device restarted, as it reported once it was back. Ordinary deep-sleep
// wakes are 'wake' events instead.
export type DeviceRestartReason = 'powerOn' | 'powerLoss' | 'crash'

// What woke a device from deep sleep: its regular timer, the accelerometer
// (the car moved), or the power switch being turned back on.
export type DeviceWakeReason = 'timer' | 'accelerometer' | 'powerSwitch'

// One step of the device's motion-wake state machine. 'checking' / 'activity' /
// 'motionOn' start a check for movement (after a wake, on a jolt while awake,
// or because motion wake was switched on); 'moving' is a fast fix; 'noMotion'
// ends a check with the car parked, 'stopped' ends a trip; 'motionOff' is
// motion wake switched off.
export type DeviceMotionReason =
  | 'checking'
  | 'activity'
  | 'motionOn'
  | 'moving'
  | 'noMotion'
  | 'stopped'
  | 'motionOff'

// A search for the tracker's known Bluetooth devices ('found' / 'notFound'), or
// somebody changing the list of them.
export type DeviceBluetoothReason =
  | 'found'
  | 'notFound'
  | 'deviceAdded'
  | 'deviceRenamed'
  | 'deviceRemoved'

export type DeviceEventReason =
  | DeviceOfflineReason
  | DeviceRestartReason
  | DeviceWakeReason
  | DeviceMotionReason
  | DeviceBluetoothReason

export type DeviceEventKind = 'offline' | 'restart' | 'wake' | 'motion' | 'bluetooth'

// Decided by the API alone, lowest first. 'normal' is expected behaviour (a
// planned sleep), 'alert' needs attention (low battery), 'error' is a fault.
export type DeviceEventSeverity = 'normal' | 'alert' | 'error'

// The latest offline event, carried on every DeviceDto for the status badge.
export interface DeviceOfflineEventDto {
  reason: DeviceOfflineReason
  severity: DeviceEventSeverity
  // When it went offline — the server's receive time for a live goodbye, the
  // device's clock for one it kept on its SD card while out of range.
  occurredAt: string
  // How long the device expected to be away, when it said (a planned sleep).
  sleepSeconds: number | null
}

// One row of the Events tab.
export interface DeviceEventDto {
  id: number
  kind: DeviceEventKind
  reason: DeviceEventReason
  severity: DeviceEventSeverity
  // When it happened — the event's time, which the list is ordered by. Equal
  // to receivedAt for a live message; earlier for one that waited on the
  // device's SD card while it was out of range.
  occurredAt: string
  // When the server received it.
  receivedAt: string
  // The device's own clock at the time, when it trusted one.
  deviceTime: string | null
  // Battery percent the device last knew; 0 is the "charging" sentinel.
  batteryPct: number | null
  sleepSeconds: number | null
  // A short machine code qualifying an error, e.g. 'gnss_init'; for a Bluetooth
  // search, what started it (BluetoothSearchTrigger).
  detail: string | null
  // For a change somebody made to the Bluetooth list: who, the device's name at
  // the time, and for a rename the name before it. The person is null once their
  // account has been erased.
  actorName: string | null
  subjectName: string | null
  previousName: string | null
  // The known Bluetooth devices a search found; empty for every other event.
  foundDeviceNames: string[]
}

// One row in GET /api/access?deviceId=X — the four capability flags a user
// holds on the device. Only active grants are returned.
export type AccessDto = {
  id: number
  userId: number
  deviceId: string
  // Null once the account that created the grant has been erased: the grant
  // survives so the other user keeps their access, but the link to whoever
  // handed it out does not.
  grantedBy: number | null
  dateRegistration: string
  canRead: boolean
  canDelete: boolean
  canShare: boolean
  canModifySettings: boolean
  // The grant of the account that registered the device. The API refuses to
  // edit or revoke it, so the dashboard does not offer to.
  isOwner: boolean
  // How many of the tracker's known Bluetooth devices this person added. Removing
  // them asks whether those go too.
  bluetoothDeviceCount: number
}

// POST /api/devices. The server grants the creator full access. There is no
// list of people to share with: sharing happens afterwards, by invitation link
// (see AccessInvitationCreateRequestDto), and only once the other person accepts.
export type DeviceCreateRequestDto = {
  deviceId: string
  displayName?: string
  // The operator confirming they may lawfully track this vehicle and will tell
  // the people who drive it. Required, not optional: the server refuses the
  // request with 400 unless it is true, and the acceptance time is stamped on
  // the device row. Typed as required here so a caller cannot forget it.
  trackingDeclarationAccepted: boolean
}

// Everything needed to flash the firmware for a device. Contains the *public*
// key only — the matching private key is encrypted at rest in the API database
// and has no code path out of it, which is what stops the broker (or anyone who
// steals the tracker) from reading positions.
export type DeviceProvisioningDto = {
  deviceId: string
  displayName: string | null
  telemetryTopic: string
  configTopic: string
  // Topic the API confirms stored fixes on. The firmware only clears a fix from
  // its SD queue once it is named here, so a fix the API rejects is no longer
  // lost to a broker-level ack that proved nothing.
  ackTopic: string
  brokerUri: string
  publicKeyPem: string
  // SHA-256 of the SPKI bytes, uppercase hex. Lets you confirm the flashed
  // firmware carries the key this device expects without handling key material.
  publicKeyFingerprint: string
  // Fingerprint of the device's *ack* public key, or null when none has been
  // imported — in which case the API sends this device no delivery acks.
  // Note the key roles invert for acks: the device holds that private key, so it
  // is generated off-server and never travels in this payload.
  ackPublicKeyFingerprint: string | null
  // A COMPLETE Config.h for this device — the firmware's own template with this
  // device's id, topics, broker URI, receiver public key and current setting
  // defaults filled in. Save it as ESP32/src/config/Config.h and build.
  //
  // Four constants arrive deliberately empty (kWifiSsid, kWifiPassword,
  // kMqttPassword, kDeviceAckPrivateKeyPem): they are secrets the server does
  // not have and, in the ack key's case, must never have. The dashboard fills
  // them in locally — see utils/configSecrets.ts.
  configSnippet: string
}

// POST /api/devices/{deviceId}/ack-key — stores the PUBLIC half of an ack key
// pair the browser has just generated. The private half is never in this
// payload: for acks the API encrypts and the device decrypts, so the device
// owns that half and the server may only ever hold the public one.
export type ImportAckKeyRequestDto = {
  ackPublicKeyPem: string
}

export type AckKeyImportedDto = {
  // SHA-256 of the SPKI bytes, uppercase hex — compare it against the key that
  // went into the device's Config.h to confirm the two are a pair.
  ackPublicKeyFingerprint: string
}

// 201 response of POST /api/devices — the new device row plus its provisioning
// block, so the dashboard can add the card and show the snippet in one step.
export type DeviceCreatedDto = {
  device: DeviceDto
  provisioning: DeviceProvisioningDto
}

// ---------------------------------------------------------------------------
// Remote device settings.
//
// These values are the document the API publishes — retained — to
// devices/<id>/config, and the firmware caches on its SD card. Every save
// creates a new immutable *revision*; nothing is ever edited in place. The
// device echoes the revision number back in each position report, which is how
// the dashboard can tell "published" from "actually running".
//
// The min/max noted on each field mirror the firmware's clamps in
// ESP32/src/config/Config.h and the API's [Range] attributes. The API rejects
// out-of-range values with a 400; the device, having nobody to ask, clamps.
// ---------------------------------------------------------------------------

export type DeviceConfigValuesDto = {
  // Seconds between position reports. 5 … 86400.
  intervalSeconds: number
  // Power the modem down and deep-sleep between reports. Large battery saving
  // above a few minutes, at the cost of a cold GNSS fix every cycle.
  sleepBetween: boolean
  // How long to chase a GNSS lock before giving up on a cycle. 15 … 900.
  fixTimeoutSeconds: number
  // How many undelivered fixes the SD queue may hold before the oldest are
  // dropped. 100 … 100000. A count, not a duration: a queued line is bare
  // ciphertext with no timestamp to age it by. One fix is queued per reporting
  // cycle, so the UI turns it into an approximate duration for the reader.
  queueMaxFixes: number
  // Hours between attempts on a fix the API rejected. 1 … 720.
  retryIntervalHours: number
  // Hours after which a still-rejected fix is abandoned. 0 … 8760, where 0
  // means "never give up".
  retryMaxAgeHours: number
  // How often an *awake* device asks the broker to re-send its configuration.
  // 60 … 86400. Only a backstop: a saved change normally reaches the device by
  // push within a second, because it holds an open subscription. It has no
  // effect at all while sleepBetween is on — a sleeping device re-reads its
  // configuration on every wake anyway.
  configCheckSeconds: number

  // ---- Motion wake --------------------------------------------------------
  // intervalSeconds, sleepBetween and fixTimeoutSeconds above are the STANDBY
  // set, used while the car is parked; the other four above apply in both
  // modes. The eight below add a MOVING copy of those three and the knobs that
  // switch between the two. They are flat, like everything else here.

  // Wake the sleeping tracker when the accelerometer feels the car move, and
  // switch between the standby and moving sets. Off, the moving set is unused.
  motionEnabled: boolean
  // Accelerometer wake threshold in milli-g. 63 … 2000. The sensor works in
  // 62.5 mg steps and the firmware rounds to the nearest, so 63 is step 1 —
  // the most sensitive setting. The default 188 is step 3 (187.5 mg).
  motionThresholdMg: number
  // A GNSS fix counts as "moving" when its speed is strictly above this, in
  // km/h. 1 … 50.
  motionSpeedKmph: number
  // After any wake from standby, how long to look for a moving fix before
  // going back to sleep. 30 … 3600 seconds.
  motionWakeWaitSeconds: number
  // How long after the last moving fix the device stays in moving mode before
  // falling back to standby. 60 … 7200 seconds.
  motionStopWaitSeconds: number
  // The moving set. Each mirrors the standby setting of the same name, with the
  // same bounds; only the defaults differ (it reports every 30 s by default).
  movingIntervalSeconds: number
  movingSleepBetween: boolean
  movingFixTimeoutSeconds: number

  // ---- Known Bluetooth devices -------------------------------------------
  // Whether the tracker looks for them when the car moves.
  bluetoothEnabled: boolean
  // Seconds from one search to the next while it keeps moving. 60 … 86400.
  bluetoothIntervalSeconds: number
  // How long one search looks before it reports "nobody". 10 … 300 seconds.
  bluetoothSearchSeconds: number
}

// One revision, as returned by the state and history endpoints.
export type DeviceConfigVersionDto = {
  // Unique and increasing per device, starting at 1.
  version: number
  values: DeviceConfigValuesDto
  createdAt: string
  // Display name of whoever saved it, or null for a revision with no human
  // author — the one created with the device, the one seeded for devices that
  // predate remote settings, and every revision the scheduler wrote.
  createdBy: string | null
  // What produced it. Without this a scheduled revision is indistinguishable
  // from the two authorless rows above, and the history cannot answer the one
  // question it is opened to answer: why did this tracker change at 22:00?
  source: 'manual' | 'schedule'
  // Name of the profile a scheduled revision came from, or null. Goes null once
  // that profile is deleted — the revision keeps its values regardless, because
  // this is a label, not a lookup.
  sourceProfileName: string | null
}

// GET /api/devices/{deviceId}/config — what the device should be running and
// what it last confirmed it is running, both with full values. Having both is
// what lets the UI show "reporting every 60 s, will become every 300 s" while a
// change is pending, instead of two bare version numbers.
export type DeviceConfigStateDto = {
  desired: DeviceConfigVersionDto
  // Null when the device has never reported a revision — a device that has not
  // checked in yet, or firmware older than the settings-version protocol.
  applied: DeviceConfigVersionDto | null
  appliedAt: string | null
  // True when the device has confirmed the desired revision. False is normal,
  // not an error: the change is published and waiting to be picked up.
  isInSync: boolean
  lastSeenAt: string | null
}

// GET /api/devices/{deviceId}/report-interval — how often the device should be
// reporting under the plan in force now, for the map's overdue pin. Worked out by
// the server because it needs the settings and the schedule, which only
// canModifySettings may read, while every viewer of the map needs the answer.
export type DeviceReportIntervalDto = {
  // The longest the device may stay quiet between reports under any settings that
  // may be in force (the current plan's standby interval, as a rule). Null when the
  // device is retired or has no stored settings.
  maxIntervalSeconds: number | null
  // How old the latest fix may get before it counts as overdue — a fixed multiple
  // of the interval, chosen by the server. Null whenever the interval is.
  overdueAfterSeconds: number | null
}

// PUT /api/devices/{deviceId}/config — a full replacement, not a patch. Sending
// the values already in force is a no-op that adds no revision.
//
// `acknowledgeOverride` only matters on a device whose schedule is ENABLED,
// where a manual save is temporary: it holds until the next scheduled switch and
// is then reasserted. The API refuses such a save without it, so the surprise
// cannot happen silently. On a device with no schedule — which is every device
// until someone sets one up — it is ignored.
export type DeviceConfigUpdateRequestDto = DeviceConfigValuesDto & {
  acknowledgeOverride?: boolean
}

// ---------------------------------------------------------------------------
// Settings schedules
//
// A schedule switches a device between named PROFILES on a weekly timetable.
// The API evaluates it and pushes the result the same way a manual save does —
// the firmware never learns a schedule exists.
//
// EVERY TIME BELOW IS UTC. The API has no notion of a local time and never
// converts one; `utils/schedule.ts` owns both directions, because the browser is
// the only party that knows the reader's offset. The trade-off that comes with
// that: a window entered as 22:00 in winter is stored as 21:00Z and renders as
// 23:00 local after the spring DST change — the stored instant did not move, the
// local clock did. Every rule shows both times so this is visible, and
// re-entering the time is the fix.
// ---------------------------------------------------------------------------

// A named set of the seven settings. `values` is the same shape a revision
// carries, so the profile editor reuses the settings form's controls wholesale.
export type DeviceConfigProfileDto = {
  id: string
  name: string
  values: DeviceConfigValuesDto
  createdAt: string
  updatedAt: string
  createdBy: string | null
}

// One weekly window that selects a profile.
export type DeviceScheduleRuleDto = {
  id: string
  profileId: string
  // Resolved server-side so no rendering has to look it up and risk a bare id.
  profileName: string
  // 7-bit mask of the UTC weekdays the window opens on; bit 0 is Sunday.
  daysMaskUtc: number
  // Minutes past UTC midnight; 0 … 1439.
  startMinuteUtc: number
  // 1 … 1440, end exclusive. A duration rather than an end time: it needs no
  // midnight-wrap convention and survives timezone conversion untouched.
  durationMinutes: number
  // Lower wins where windows overlap.
  priority: number
  isEnabled: boolean
}

// What the schedule resolves to now, computed by the server — never by the
// client, even though it could. The server is what ACTS on this answer, and a
// dashboard with a second opinion would be the one believed, being on screen.
export type DeviceScheduleStatusDto = {
  activeProfileId: string | null
  activeProfileName: string | null
  // Null when the fallback won rather than a rule.
  activeRuleId: string | null
  // Null when the schedule resolves the same way all week, so there is no
  // meaningful "since" to show.
  activeSince: string | null
  // Null when the profile never changes.
  nextChangeAt: string | null
  nextProfileId: string | null
  nextProfileName: string | null
  // What the DEVICE last said it was running. The tracker evaluates the schedule
  // itself, from a bundle cached on its SD card, so that it keeps switching with
  // no broker in reach — these fields are how the dashboard shows whether it is
  // actually doing so. Null on firmware that predates that, and on a device that
  // has not reported since.
  reportedProfileId: string | null
  reportedProfileName: string | null
  // The FIX time of that report, not its arrival time.
  reportedAt: string | null
  bundleVersion: number
  reportedScheduleVersion: number | null
  // Whether the device was running what the rules called for AT reportedAt.
  // Null when there is nothing to compare. False is a genuine disagreement, and
  // the server will already be correcting it.
  isDeviceInStep: boolean | null
}

// A manual change holding the schedule off. Present only while live — branch on
// its presence rather than comparing `until` to the browser's clock, which is
// not the server's and would disagree near the boundary.
export type DeviceScheduleOverrideDto = {
  until: string
  resumingProfileId: string | null
  resumingProfileName: string | null
}

// GET /api/devices/{deviceId}/schedule, and the answer to every mutation below.
export type DeviceScheduleStateDto = {
  enabled: boolean
  fallbackProfileId: string | null
  profiles: DeviceConfigProfileDto[]
  rules: DeviceScheduleRuleDto[]
  // Null while `enabled` is false: nothing is acting on the rules, so a
  // confident "in force now" would be fiction.
  status: DeviceScheduleStatusDto | null
  override: DeviceScheduleOverrideDto | null
  // When the worker last completed a pass. Null on an enabled schedule means it
  // never has — "waiting for the scheduler", not an answer already acted on.
  evaluatedAt: string | null
}

// PUT /api/devices/{deviceId}/schedule. Enabling without a fallback is refused:
// it would leave every uncovered hour undefined.
export type UpdateDeviceScheduleRequestDto = {
  enabled: boolean
  fallbackProfileId: string | null
}

// POST/PUT .../schedule/profiles — name plus the settings values, flattened the way
// the API's request record spells them.
export type SaveConfigProfileRequestDto = DeviceConfigValuesDto & {
  name: string
}

// POST/PUT .../schedule/rules — a full replacement, in UTC minutes.
export type SaveScheduleRuleRequestDto = {
  profileId: string
  daysMaskUtc: number
  startMinuteUtc: number
  durationMinutes: number
  priority: number
  isEnabled: boolean
}

// POST /api/access/invitations — make a single-use link that lets whoever
// accepts it share this device. Addressed to nobody: the sharer sends the link
// however they like. CanRead is implicit; CanShare coerces CanModifySettings on.
export type AccessInvitationCreateRequestDto = {
  deviceId: string
  canDelete: boolean
  canShare: boolean
  canModifySettings: boolean
}

// An open invitation as the sharing list shows it — never with its token.
export type AccessInvitationDto = {
  id: string
  deviceId: string
  createdByUserId: number
  canDelete: boolean
  canShare: boolean
  canModifySettings: boolean
  createdAt: string
  expiresAt: string
}

// POST /api/access/invitations response. `token` is the one and only copy of
// the link's secret: show the link once, never store it.
export type AccessInvitationCreatedDto = {
  invitation: AccessInvitationDto
  token: string
}

// POST /api/access/invitations/preview — what the link offers, before deciding.
export type AccessInvitationPreviewDto = {
  deviceId: string
  deviceDisplayName: string | null
  inviterFirstName: string
  inviterLastName: string
  canDelete: boolean
  canShare: boolean
  canModifySettings: boolean
  expiresAt: string
  // True when the caller can already see the device; accepting would answer 409.
  alreadyHasAccess: boolean
}

// PUT /api/access/{id} — overwrite the capability set on an existing grant.
// A full replacement, not a patch: an omitted flag means "off".
export type AccessUpdateRequestDto = {
  canDelete: boolean
  canShare: boolean
  canModifySettings: boolean
}

// PUT /api/users/{id} — update first/last name. Both fields are optional;
// omitting one leaves it unchanged on the server.
export type UserUpdateRequestDto = {
  firstName?: string
  lastName?: string
}

// PUT /api/users/{id}/password — change the account password. Requires the
// current password as proof of identity; both fields are required.
export type ChangePasswordRequestDto = {
  currentPassword: string
  newPassword: string
}

// PUT /api/me/devices/{deviceId}/alias — set (or clear) a personal display
// name. Sending an empty string removes the alias.
export type DeviceAliasUpdateRequestDto = {
  alias: string
}

// ---------------------------------------------------------------------------
// Privacy and data-subject rights (GDPR)
// ---------------------------------------------------------------------------

// GET /api/privacy/policy — public. The registration form reads the version so
// it can echo back exactly the policy it displayed; the server refuses a
// registration that acknowledges anything else.
export interface PrivacyPolicyDto {
  version: string
  controllerName: string
  controllerContactEmail: string
}

// GET / PUT /api/me/maps-consent — the account's standing agreement to load the
// Google map. Both null when there is none. Not on UserProfileDto, which is also
// handed to other users.
export interface MapsConsentDto {
  version: string | null
  grantedAt: string | null
}

// PUT /api/me/maps-consent — the prompt version the person was shown.
export interface MapsConsentGrantRequestDto {
  version: string
}

// DELETE /api/me — permanent account erasure. The password is proof of
// identity: a stolen session cookie must not be enough to destroy an account.
export interface DeleteAccountRequestDto {
  password: string
}

// What the erasure actually removed. Shown to the user rather than swallowed,
// because the scope is not obvious — a device somebody else still uses survives.
export interface AccountErasureResultDto {
  devicesDeleted: number
  devicesRetained: number
  positionsDeleted: number
  grantsDeleted: number
  grantsAnonymised: number
  // Temporary share links this account had created, destroyed with it. Unlike a
  // grant handed to another person, a share link is not left standing: nobody
  // would remain who could revoke one.
  shareLinksDeleted: number
  // Connection-history rows erased with the deleted devices.
  deviceEventsDeleted: number
}

// DELETE /api/devices/{deviceId}/positions — erases a location history, and the
// device's connection events over the same range with it.
export interface PositionErasureResultDto {
  deletedCount: number
  deletedEventCount: number
}

// ---------------------------------------------------------------------------
// Temporary share links
//
// Two audiences share this section and it is worth keeping them straight. The
// *creator* types are the management UI's, and carry no secret: the link and its
// code exist only in the single ShareLinkCreatedDto returned when one is minted.
// The *visitor* types are what an anonymous share page receives, and are
// deliberately thin — no device id, no owner, no account.
// ---------------------------------------------------------------------------

// How much history a link exposes. `latestOnly` is one pin, refreshing; the
// server ignores any requested time range for it, so the track cannot be walked
// backwards a fix at a time.
export type ShareScope = 'latestOnly' | 'fullTrack'

// A link's lifecycle state, derived server-side from its timestamps and counters
// so "is this live" has one answer, produced by the clock that enforces it.
export type ShareLinkStatus =
  | 'active'
  | 'scheduled'
  | 'expired'
  | 'revoked'
  | 'coolingDown'

// One corner of the area a link is limited to.
export interface ShareZonePointDto {
  latitude: number
  longitude: number
}

// A Bluetooth device a link accepts. Named here because one removed from the
// tracker since is no longer in BluetoothOverviewDto.
export interface ShareLinkBluetoothDeviceDto {
  id: string
  name: string
  isRemoved: boolean
}

// GET /api/shares?deviceId= — one share link as its creator sees it.
export interface ShareLinkDto {
  id: string
  deviceId: string
  // What the visitor sees the tracker called, and the creator's own note.
  label: string
  // No link and no code: the server keeps only digests of them, so they exist
  // only in the ShareLinkCreatedDto of the create or reissue that minted them. A
  // lost link is reissued, not looked up.
  validFrom: string
  validUntil: string
  scope: ShareScope
  includeSpeed: boolean
  includeBattery: boolean
  status: ShareLinkStatus
  createdAt: string
  revokedAt: string | null
  successfulRedeems: number
  lastAccessedAt: string | null
  // Consecutive wrong codes since the last success. Surfaced because it is the
  // only signal a creator gets that somebody is working on their link — nothing
  // about the visitor is stored.
  failedAttempts: number
  lockedUntil: string | null
  // The two optional conditions, null when off. They pick which positions the
  // link shows and have no bearing on `status`.
  bluetoothDevices: ShareLinkBluetoothDeviceDto[] | null
  zone: ShareZonePointDto[] | null
}

// POST /api/shares.
export interface ShareLinkCreateRequestDto {
  deviceId: string
  label?: string
  validFrom: string
  validUntil: string
  scope: ShareScope
  includeSpeed: boolean
  includeBattery: boolean
  // Null for no condition; an empty list is refused.
  bluetoothDeviceIds: string[] | null
  zone: ShareZonePointDto[] | null
}

// The 201 body, and the only time the two secrets exist outside the creator's
// screen. Neither is stored in recoverable form: losing this response means
// reissuing the link, which is the intended behaviour rather than a gap.
//
// `token` is not a URL. The page composes one from the origin and base path it
// is already running under, which keeps a "public base URL" setting — one more
// thing to get wrong behind the deployment's path prefix — out of existence.
export interface ShareLinkCreatedDto {
  share: ShareLinkDto
  token: string
  passphrase: string
}

// POST /api/shares/redeem. The token travels in the body, never the URL.
export interface ShareRedeemRequestDto {
  token: string
  passphrase: string
}

// What a visitor is told about the share they opened — and the boundary of what
// they are ever told. No device id, no owner, no account, and no word about the
// link's conditions: an empty view looks the same whatever emptied it.
export interface ShareSessionDto {
  label: string
  validFrom: string
  validUntil: string
  scope: ShareScope
  includeSpeed: boolean
  includeBattery: boolean
}

// One fix as a visitor sees it. Compare PositionDto: no id, no deviceId, no
// receivedAt, no altitude, no accelerometer. The two optional fields are null
// unless the creator opted in.
export interface SharedPositionDto {
  timestamp: string
  latitude: number
  longitude: number
  speedKmph: number | null
  batteryPct: number | null
}

// GET /api/shares/view — the share and its fixes in one response, so a reload
// (where the cookie survives but the page has forgotten everything) is a single
// request that either works or does not.
export interface SharedViewDto {
  share: ShareSessionDto
  positions: SharedPositionDto[]
  // When the newest fix above stops being current and the map's pin turns red.
  // Null with no fixes or an unknown reporting interval. The settings behind it
  // are not sent (the threshold can be worked out from the newest fix's time).
  overdueAfter: string | null
}

// PUT /api/shares/{shareId} — a full replacement of the editable fields, not a
// patch. No device (a link stays on the tracker it was minted for) and no
// secrets: the link and code are unrecoverable by design, so "change the code"
// is a new link rather than an edit.
export interface ShareLinkUpdateRequestDto {
  label?: string
  validFrom: string
  validUntil: string
  scope: ShareScope
  includeSpeed: boolean
  includeBattery: boolean
  bluetoothDeviceIds: string[] | null
  zone: ShareZonePointDto[] | null
}

// ---------------------------------------------------------------------------
// Trips and journeys
//
// The server detects trips from the device's positions and stores only each
// trip's start and end time; every figure below is recomputed from the
// positions for each response, and the journey is decided by the database.
// While a field could not be computed within the request's budget,
// `statsPending` is true and those fields are null — fetch the single trip to
// fill them in.
// ---------------------------------------------------------------------------

// How a trip ended: a real stop, a long silence across which the car moved,
// or nothing yet (it may still be going).
export type TripEndKind = 'stay' | 'gap' | 'open'

// How a trip got its journey, in order of precedence: placed by hand, by a
// location rule (where it started or ended), or by a journey's dates.
export type TripJourneySource = 'manual' | 'locationRule' | 'dateRange'

export interface TripSummaryDto {
  id: number
  // The stored start: the trip's first moving fix (UTC). The list's order.
  startTime: string
  // When the car left — the last parked fix when the tracker was awake.
  departure: string | null
  endTime: string | null
  endKind: TripEndKind | null
  inProgress: boolean
  distanceMeters: number | null
  durationSeconds: number | null
  movingSeconds: number | null
  averageSpeedKmph: number | null
  movingAverageSpeedKmph: number | null
  maxSpeedKmph: number | null
  hasGap: boolean
  pointCount: number | null
  // The journey the trip is in now: pinned by hand, by a location rule, or by
  // a journey's dates.
  journeyId: string | null
  journeyPinned: boolean
  // How it got there; null when it is in no journey and not pinned.
  journeySource: TripJourneySource | null
  // The location rule that placed it, and whether the rule matched its end
  // (true) or its start (false); both null without a rule.
  locationRuleId: string | null
  locationRuleAtEnd: boolean | null
  name: string | null
  statsPending: boolean
  // Which known Bluetooth devices were in the car; null when the tracker knew
  // none at the time.
  bluetooth: TripBluetoothDto | null
}

// GET /api/devices/{deviceId}/trips?journey=all|none|{id}&before=&limit=
export interface TripPageDto {
  items: TripSummaryDto[]
  // Pass back as `before` for the next (older) page; null on the last page.
  nextCursor: string | null
  // Older trips are being recomputed (new thresholds, or a late backlog).
  isRecalculating: boolean
}

// PUT /api/devices/{deviceId}/trips/{tripId} — an empty name clears it.
export interface TripRenameRequestDto {
  name: string
}

// POST /api/devices/{deviceId}/trips/assign — pin to a journey (null = to no
// journey), or `automatic: true` to hand the trips back to the date ranges.
export interface TripAssignRequestDto {
  tripIds: number[]
  journeyId: string | null
  automatic: boolean
}

export interface TripAssignResultDto {
  moved: number
}

// GET /api/devices/{deviceId}/trips/summary?from=&to=&journeyId= — the
// journey dialog's preview of a date range.
export interface TripRangeSummaryDto {
  tripCount: number
  // Trips in the range placed by hand somewhere other than the edited journey.
  pinnedElsewhereCount: number
  distanceMeters: number | null
  durationSeconds: number | null
  statsPending: boolean
}

export interface JourneyDto {
  id: string
  parentId: string | null
  name: string
  // The live auto-include range [rangeFrom, rangeTo), or both null.
  rangeFrom: string | null
  rangeTo: string | null
  // Trips directly in this journey / including its sub-journeys.
  tripCount: number
  totalTripCount: number
}

// GET /api/devices/{deviceId}/journeys — flat; build the tree from parentId.
export interface JourneyListDto {
  journeys: JourneyDto[]
  allTripCount: number
  unassignedTripCount: number
}

// POST / PUT /api/devices/{deviceId}/journeys[/{journeyId}]
export interface JourneySaveRequestDto {
  name: string
  parentId: string | null
  rangeFrom: string | null
  rangeTo: string | null
  // Also move trips in the range that were placed by hand elsewhere.
  includePinned: boolean
  // A place whose trips join this journey, saved in the same transaction (a
  // refused place keeps the journey from being saved too). Absent or null
  // leaves the journey's place rules as they are.
  place?: JourneyPlaceDto | null
  // One of this journey's rules in force to end instead; not with `place`.
  endPlaceRuleId?: string | null
}

// The place a journey's dialog sets: a location rule for this journey.
export interface JourneyPlaceDto {
  // The journey's own rule in force this replaces; null adds a new rule.
  ruleId: string | null
  name: string | null
  latitude: number
  longitude: number
  radiusMeters: number
  matchStart: boolean
  matchEnd: boolean
  // Local midnight of the first day, as UTC ISO.
  validFrom: string
}

// GET /api/devices/{deviceId}/journeys/{journeyId}/summary — totals including
// sub-journeys, computed on request.
export interface JourneySummaryDto {
  tripCount: number
  distanceMeters: number | null
  durationSeconds: number | null
  movingSeconds: number | null
  statsPending: boolean
}

// Why a location rule stopped being in force.
export type LocationRuleEndReason = 'user' | 'journeyDeleted'

// GET /api/devices/{deviceId}/location-rules — in force first, then ended
// ones (the history). A rule places every unpinned trip that starts or ends
// within radiusMeters of the point and starts in [validFrom, endedAt).
export interface LocationRuleDto {
  id: string
  // Null only on an ended rule whose journey was deleted at the top level;
  // endReason is then 'journeyDeleted', or 'user' if it had already ended.
  journeyId: string | null
  name: string | null
  latitude: number
  longitude: number
  radiusMeters: number
  matchStart: boolean
  matchEnd: boolean
  validFrom: string
  endedAt: string | null
  endReason: LocationRuleEndReason | null
  createdAt: string
  updatedAt: string
  // Trips the rule places right now.
  tripCount: number
}

// POST / PUT /api/devices/{deviceId}/location-rules[/{ruleId}] — PUT only
// while the rule is in force; it applies to past trips since validFrom too.
// End a rule with POST …/location-rules/{ruleId}/end (no body).
export interface LocationRuleSaveRequestDto {
  journeyId: string
  name: string | null
  latitude: number
  longitude: number
  radiusMeters: number
  matchStart: boolean
  matchEnd: boolean
  // Local midnight of the first day, as UTC ISO.
  validFrom: string
}

export interface LocationRulePreviewPointDto {
  tripId: number
  kind: 'start' | 'end'
  latitude: number
  longitude: number
}

// GET /api/devices/{deviceId}/location-rules/preview?latitude=&longitude=
//   &radiusMeters=&matchStart=&matchEnd=&validFrom=&excludeRuleId=
export interface LocationRulePreviewDto {
  tripCount: number
  startCount: number
  endCount: number
  // Matched trips placed by hand — they stay where they are.
  pinnedCount: number
  // Matched trips another rule places now; precedence decides which keeps them.
  otherRuleCount: number
  points: LocationRulePreviewPointDto[]
  pointsTruncated: boolean
}

// GET / PUT /api/devices/{deviceId}/trip-settings — server-side only; the
// tracker never sees these. A change recomputes the device's trips.
export interface TripSettingsDto {
  minStopSeconds: number
  stopRadiusMeters: number
  minTripDistanceMeters: number
  isDefault: boolean
}

export interface TripSettingsUpdateRequestDto {
  minStopSeconds: number
  stopRadiusMeters: number
  minTripDistanceMeters: number
}

// ---------------------------------------------------------------------------
// Known Bluetooth devices: the phones, watches and tags a tracker recognises.
//
// The pairing itself lives in the tracker's flash; the API holds only what is
// here. Adding, renaming and removing need canModifySettings; every account with
// access sees the list, and a temporary share link sees none of it.
// ---------------------------------------------------------------------------

export type BluetoothCategory = 'phone' | 'watch' | 'audio' | 'tag' | 'computer' | 'other'

// How hard a device is to imitate: 'secure' was paired with a code compared on
// both screens, 'weak' without one (headphones have no screen), and 'copyable'
// cannot pair at all, so only its address — which anybody nearby can copy —
// tells the tracker it is there.
export type BluetoothProtection = 'secure' | 'weak' | 'copyable'

// What started a search: the car moving off, or the interval while it drives.
export type BluetoothSearchTrigger = 'accelerometer' | 'interval'

// Whether devices can be paired yet: the tracker's command key is missing, its
// firmware has never announced Bluetooth, or everything is in place.
export type BluetoothSetup = 'needsKey' | 'needsFirmware' | 'ready'

export interface DeviceBluetoothAlertDto {
  occurredAt: string
  trigger: BluetoothSearchTrigger
}

export interface BluetoothDeviceDto {
  id: string
  // One name for everybody with access.
  name: string
  category: BluetoothCategory
  protection: BluetoothProtection
  // Null once that account has been erased.
  addedByName: string | null
  addedAt: string
  lastSeenAt: string | null
  // Since when the tracker no longer has it (flash wiped, board swapped). It has
  // to be removed and paired again.
  missingSince: string | null
}

// GET /api/devices/{deviceId}/bluetooth
export interface BluetoothOverviewDto {
  setup: BluetoothSetup
  // The PUBLIC key the firmware checks commands with; null without
  // canModifySettings.
  commandPublicKeyPem: string | null
  maxDevices: number
  devices: BluetoothDeviceDto[]
}

// PUT /api/devices/{deviceId}/bluetooth/{id}
export interface BluetoothDeviceUpdateRequestDto {
  name: string
  category: BluetoothCategory
}

export type BluetoothPairingState =
  | 'idle'
  | 'waiting'
  | 'scanning'
  | 'pairing'
  | 'confirm'
  | 'paired'
  | 'failed'

export type BluetoothPairingFailure =
  | 'trackerSilent'
  | 'timeout'
  | 'rejected'
  | 'notSupported'
  | 'limitReached'
  | 'error'

// One device in range of the tracker during a pairing. Most belong to strangers,
// so the server keeps them only for as long as the pairing takes.
export interface BluetoothCandidateDto {
  number: number
  // Null when it broadcasts none.
  name: string | null
  category: BluetoothCategory
  signalDbm: number | null
  canPair: boolean
}

// GET /api/devices/{deviceId}/bluetooth/pairing
export interface BluetoothPairingDto {
  state: BluetoothPairingState
  // Only the person who started a pairing sees the candidates and the code.
  startedByYou: boolean
  startedAt: string | null
  expiresAt: string | null
  candidates: BluetoothCandidateDto[]
  selectedCandidate: number | null
  code: string | null
  failure: BluetoothPairingFailure | null
  pairedDeviceId: string | null
}

// POST /api/devices/{deviceId}/bluetooth/pairing/select
export interface BluetoothPairingSelectRequestDto {
  candidate: number
  name: string
  category: BluetoothCategory
}

// POST /api/devices/{deviceId}/bluetooth/pairing/confirm
export interface BluetoothPairingConfirmRequestDto {
  codesMatch: boolean
}

// 'known' — somebody was found at least once; 'none' — searches ran and found
// nobody (the red alert); 'noData' — no search ran during the trip.
export type TripBluetoothStatus = 'known' | 'none' | 'noData'

export interface TripBluetoothSpanDto {
  from: string
  to: string
}

export interface TripBluetoothDeviceDto {
  id: string
  name: string
  category: BluetoothCategory
  protection: BluetoothProtection
  seenCount: number
  spans: TripBluetoothSpanDto[]
}

export interface TripBluetoothDto {
  status: TripBluetoothStatus
  searchCount: number
  emptySearchCount: number
  devices: TripBluetoothDeviceDto[]
}

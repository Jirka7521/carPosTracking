namespace CarPosAPI.Services.Common;

/// <summary>
/// The stable, machine-readable name of every failure this API reports, sent as
/// the <c>code</c> extension of each ProblemDetails response.
///
/// <para>
/// <b>Why codes exist next to the English <c>detail</c>:</b> the frontend is
/// translated, and the only thing it could key a translation on before was the
/// English sentence itself — so rewording a message on the server silently broke
/// the Czech one. A code is a contract instead: the sentence may change freely,
/// the code may not. The frontend looks each one up as <c>errors:api.&lt;code&gt;</c>
/// (FE/src/i18n/locales/*/errors.json), so <b>a new code needs a translation
/// there in the same change</b>, and renaming one is a breaking change for it.
/// </para>
///
/// <para>
/// Codes carry exactly the information the <c>detail</c> sentence already carried
/// and nothing more — the "404, not 403" enumeration rule applies to them in the
/// same way it applies to the text.
/// </para>
///
/// <para>
/// Values a message needs (a profile name, a count) travel separately in the
/// <c>params</c> extension, see <see cref="ServiceError.Parameters"/>. A parameter
/// named <c>count</c> is what the frontend uses to choose a plural form.
/// </para>
/// </summary>
public static class ErrorCodes
{
    // ----- Accounts -----

    /// <summary>Login with an unknown email or a wrong password (deliberately one code).</summary>
    public const string InvalidCredentials = "invalidCredentials";

    /// <summary>Registration with an email that already has an account.</summary>
    public const string EmailTaken = "emailTaken";

    /// <summary>The policy version the registrant accepted is no longer current.</summary>
    public const string PrivacyPolicyChanged = "privacyPolicyChanged";

    /// <summary>
    /// Registration without a usable invite code: missing, unknown, already used or
    /// expired — deliberately one code, so the answer says nothing about which.
    /// </summary>
    public const string InviteCodeInvalid = "inviteCodeInvalid";

    /// <summary>Registration while <c>Registration:Mode</c> is <c>Closed</c>.</summary>
    public const string RegistrationClosed = "registrationClosed";

    /// <summary>The user does not exist, or is not visible to the caller.</summary>
    public const string NoSuchUser = "noSuchUser";

    /// <summary>Password change with a wrong current password.</summary>
    public const string WrongCurrentPassword = "wrongCurrentPassword";

    /// <summary>Account erasure confirmed with a wrong password.</summary>
    public const string WrongPassword = "wrongPassword";

    // ----- Devices and provisioning -----

    /// <summary>The device does not exist, or the caller has no grant on it.</summary>
    public const string NoSuchDevice = "noSuchDevice";

    /// <summary>The device id is already registered. Params: <c>deviceId</c>.</summary>
    public const string DeviceIdTaken = "deviceIdTaken";

    /// <summary>Device registration without the tracking declaration.</summary>
    public const string TrackingDeclarationRequired = "trackingDeclarationRequired";

    /// <summary>The account already has as many active devices as allowed. Params: <c>limit</c>.</summary>
    public const string DeviceLimitReached = "deviceLimitReached";

    /// <summary>The caller lacks the delete capability on the device.</summary>
    public const string NoPermissionDeleteDevice = "noPermissionDeleteDevice";

    /// <summary>The caller may not erase the device's position history.</summary>
    public const string NoPermissionDeleteData = "noPermissionDeleteData";

    /// <summary>The caller may not view the firmware configuration.</summary>
    public const string NoPermissionViewFirmware = "noPermissionViewFirmware";

    /// <summary>The caller may not change the firmware configuration.</summary>
    public const string NoPermissionChangeFirmware = "noPermissionChangeFirmware";

    /// <summary>The firmware configuration cannot be rendered without a public key.</summary>
    public const string NoStoredPublicKey = "noStoredPublicKey";

    /// <summary>An ack key import with an empty key.</summary>
    public const string AckKeyMissing = "ackKeyMissing";

    /// <summary>An ack key import that supplied a private key.</summary>
    public const string AckKeyIsPrivate = "ackKeyIsPrivate";

    /// <summary>An ack key import that is not a PEM public key.</summary>
    public const string AckKeyInvalid = "ackKeyInvalid";

    /// <summary>An ack key of the wrong size. Params: <c>bits</c>, <c>expected</c>.</summary>
    public const string AckKeyWrongSize = "ackKeyWrongSize";

    // ----- Device settings -----

    /// <summary>The caller may not view the device's settings.</summary>
    public const string NoPermissionViewSettings = "noPermissionViewSettings";

    /// <summary>The caller may not change the device's settings.</summary>
    public const string NoPermissionChangeSettings = "noPermissionChangeSettings";

    /// <summary>Settings change on a soft-deleted device.</summary>
    public const string SettingsDeviceDeleted = "settingsDeviceDeleted";

    /// <summary>A manual save on a scheduled device, without the acknowledgement.</summary>
    public const string ScheduleOverrideNeedsConfirm = "scheduleOverrideNeedsConfirm";

    /// <summary>A temporary override on a schedule that never switches.</summary>
    public const string ScheduleNeverSwitches = "scheduleNeverSwitches";

    /// <summary>Republish with nothing stored to publish.</summary>
    public const string NoStoredConfigToPublish = "noStoredConfigToPublish";

    /// <summary>The device has no stored configuration.</summary>
    public const string NoStoredConfig = "noStoredConfig";

    /// <summary>Settings saved, but the MQTT broker could not be reached (503).</summary>
    public const string BrokerUnavailable = "brokerUnavailable";

    // ----- Bluetooth -----

    /// <summary>The caller may not add, rename or remove the device's Bluetooth devices.</summary>
    public const string NoPermissionManageBluetooth = "noPermissionManageBluetooth";

    /// <summary>Bluetooth change on a soft-deleted device.</summary>
    public const string BluetoothDeviceDeleted = "bluetoothDeviceDeleted";

    /// <summary>The Bluetooth device does not exist or has been removed.</summary>
    public const string NoSuchBluetoothDevice = "noSuchBluetoothDevice";

    /// <summary>Pairing with a tracker that has no command key or no Bluetooth firmware.</summary>
    public const string BluetoothNotReady = "bluetoothNotReady";

    /// <summary>The tracker keeps as many Bluetooth devices as it can. Params: <c>limit</c>.</summary>
    public const string BluetoothLimitReached = "bluetoothLimitReached";

    /// <summary>Another pairing session is running on the tracker.</summary>
    public const string BluetoothPairingInProgress = "bluetoothPairingInProgress";

    /// <summary>A pairing step that no longer fits: the session moved on, ended or is somebody else's.</summary>
    public const string BluetoothPairingChanged = "bluetoothPairingChanged";

    // ----- Schedule -----

    /// <summary>The caller may not use the device's schedule.</summary>
    public const string NoPermissionSchedule = "noPermissionSchedule";

    /// <summary>Schedule change on a soft-deleted device.</summary>
    public const string ScheduleDeviceDeleted = "scheduleDeviceDeleted";

    /// <summary>Resume requested with no schedule configured.</summary>
    public const string NoScheduleToResume = "noScheduleToResume";

    /// <summary>The profile does not exist on this device.</summary>
    public const string NoSuchProfile = "noSuchProfile";

    /// <summary>The rule does not exist on this device.</summary>
    public const string NoSuchRule = "noSuchRule";

    /// <summary>A rule names a profile of another device.</summary>
    public const string ProfileNotOwned = "profileNotOwned";

    /// <summary>The fallback names a profile of another device.</summary>
    public const string FallbackProfileNotOwned = "fallbackProfileNotOwned";

    /// <summary>Enabling a schedule without a fallback profile.</summary>
    public const string FallbackProfileRequired = "fallbackProfileRequired";

    /// <summary>The profile limit is reached. Params: <c>max</c>.</summary>
    public const string TooManyProfiles = "tooManyProfiles";

    /// <summary>The rule limit is reached. Params: <c>max</c>.</summary>
    public const string TooManyRules = "tooManyRules";

    /// <summary>A profile name that is already taken. Params: <c>name</c>.</summary>
    public const string DuplicateProfileName = "duplicateProfileName";

    /// <summary>Deleting a profile rules still use. Params: <c>name</c>, <c>count</c>.</summary>
    public const string ProfileInUse = "profileInUse";

    /// <summary>Deleting the schedule's fallback profile. Params: <c>name</c>.</summary>
    public const string ProfileIsFallback = "profileIsFallback";

    // ----- Sharing with accounts -----

    /// <summary>The caller may not share the device.</summary>
    public const string NoPermissionShare = "noPermissionShare";

    /// <summary>The caller may not manage the device's sharing.</summary>
    public const string NoPermissionManageSharing = "noPermissionManageSharing";

    /// <summary>The user already has a grant on the device.</summary>
    public const string AccessExists = "accessExists";

    /// <summary>Removing the last grant that can share the device.</summary>
    public const string LastSharer = "lastSharer";

    /// <summary>The access grant does not exist, or is not the caller's to manage.</summary>
    public const string NoSuchAccessGrant = "noSuchAccessGrant";

    /// <summary>A sharer editing the capabilities on their own grant.</summary>
    public const string CannotChangeOwnAccess = "cannotChangeOwnAccess";

    /// <summary>Granting a capability the caller does not hold themselves.</summary>
    public const string CannotGrantUnheldCapability = "cannotGrantUnheldCapability";

    /// <summary>Editing or revoking the owner's grant.</summary>
    public const string OwnerAccessImmutable = "ownerAccessImmutable";

    /// <summary>A non-owner giving or taking <c>CanDelete</c>.</summary>
    public const string OnlyOwnerManagesDelete = "onlyOwnerManagesDelete";

    /// <summary>
    /// An invitation link that cannot be used: unknown, malformed, expired, already
    /// accepted or declined, or withdrawn — deliberately one code, like a bad share link.
    /// </summary>
    public const string InvitationInvalid = "invitationInvalid";

    /// <summary>
    /// The invitation was valid when made, but whoever made it can no longer give
    /// this access (their sharing right is gone, or the device was deleted).
    /// </summary>
    public const string InvitationNoLongerValid = "invitationNoLongerValid";

    /// <summary>Accepting an invitation one created oneself.</summary>
    public const string CannotAcceptOwnInvitation = "cannotAcceptOwnInvitation";

    /// <summary>
    /// The device already has as many open invitations as allowed. Params:
    /// <c>max</c>.
    /// </summary>
    public const string TooManyInvitations = "tooManyInvitations";

    /// <summary>Inviting people to a device that has been deleted.</summary>
    public const string InvitationDeviceDeleted = "invitationDeviceDeleted";

    /// <summary>Withdrawing an invitation that does not exist, or is not the caller's to manage.</summary>
    public const string NoSuchInvitation = "noSuchInvitation";

    // ----- Trips and journeys -----

    /// <summary>The trip does not exist on this device (it may have been merged by a recompute).</summary>
    public const string NoSuchTrip = "noSuchTrip";

    /// <summary>The journey does not exist on this device.</summary>
    public const string NoSuchJourney = "noSuchJourney";

    /// <summary>Organising trips, or changing detection thresholds, without the settings right.</summary>
    public const string NoPermissionManageTrips = "noPermissionManageTrips";

    /// <summary>A sibling journey already has that name. Params: <c>name</c>.</summary>
    public const string DuplicateJourneyName = "duplicateJourneyName";

    /// <summary>
    /// The date range partly overlaps another journey's range (ranges must be disjoint or
    /// one inside the other). Params: <c>name</c> — the other journey.
    /// </summary>
    public const string JourneyRangeOverlap = "journeyRangeOverlap";

    /// <summary>A date range with only one end, or one that ends before it starts.</summary>
    public const string JourneyRangeInvalid = "journeyRangeInvalid";

    /// <summary>Nesting deeper than allowed. Params: <c>max</c>.</summary>
    public const string JourneyTooDeep = "journeyTooDeep";

    /// <summary>Moving a journey into itself or one of its own sub-journeys.</summary>
    public const string JourneyCycle = "journeyCycle";

    /// <summary>The device already has as many journeys as allowed. Params: <c>max</c>.</summary>
    public const string TooManyJourneys = "tooManyJourneys";

    /// <summary>The location rule does not exist on this device.</summary>
    public const string NoSuchLocationRule = "noSuchLocationRule";

    /// <summary>Editing or ending a location rule that has already ended; ended rules are history.</summary>
    public const string LocationRuleEnded = "locationRuleEnded";

    /// <summary>
    /// The device already has as many location rules as allowed — in force at once, or in
    /// all including ended ones. Params: <c>max</c>.
    /// </summary>
    public const string TooManyLocationRules = "tooManyLocationRules";

    /// <summary>A location rule that matches neither where trips start nor where they end.</summary>
    public const string LocationRuleInvalid = "locationRuleInvalid";

    // ----- Share links -----

    /// <summary>The share link does not exist, or is not the caller's to manage.</summary>
    public const string NoSuchShareLink = "noSuchShareLink";

    /// <summary>A share link created without a scope.</summary>
    public const string ShareScopeRequired = "shareScopeRequired";

    /// <summary>The device's active share link limit is reached.</summary>
    public const string TooManyShareLinks = "tooManyShareLinks";

    /// <summary>Editing a revoked link.</summary>
    public const string LinkRevokedImmutable = "linkRevokedImmutable";

    /// <summary>Re-issuing a revoked link.</summary>
    public const string LinkRevoked = "linkRevoked";

    /// <summary>A sharing window that ends before it starts.</summary>
    public const string WindowEndBeforeStart = "windowEndBeforeStart";

    /// <summary>A sharing window entirely in the past.</summary>
    public const string WindowPassed = "windowPassed";

    /// <summary>A sharing window longer than allowed.</summary>
    public const string WindowTooLong = "windowTooLong";

    /// <summary>A Bluetooth condition with no devices, or with one the tracker does not know.</summary>
    public const string ShareBluetoothDevicesInvalid = "shareBluetoothDevicesInvalid";

    /// <summary>
    /// A share zone that is not one simple polygon. Params: <c>min</c> and <c>max</c>
    /// (number of corners).
    /// </summary>
    public const string ShareZoneInvalid = "shareZoneInvalid";

    /// <summary>A visitor opened a link its creator revoked.</summary>
    public const string LinkWithdrawn = "linkWithdrawn";

    /// <summary>A visitor opened a link after its window.</summary>
    public const string LinkExpired = "linkExpired";

    /// <summary>A visitor opened a link before its window.</summary>
    public const string LinkNotActiveYet = "linkNotActiveYet";

    /// <summary>A visitor typed a wrong share code.</summary>
    public const string WrongShareCode = "wrongShareCode";

    /// <summary>Too many wrong share codes. Params: <c>count</c> (minutes left).</summary>
    public const string ShareCodeCooldown = "shareCodeCooldown";

    /// <summary>A share address that does not resolve to any link.</summary>
    public const string LinkInvalid = "linkInvalid";

    /// <summary>A share session whose link has gone away.</summary>
    public const string LinkUnavailable = "linkUnavailable";

    // ----- Request-level (middleware and framework responses) -----

    /// <summary>A mutating request without a valid CSRF token.</summary>
    public const string CsrfInvalid = "csrfInvalid";

    /// <summary>The automatic DataAnnotations 400. Params: <c>fields</c>.</summary>
    public const string ValidationFailed = "validationFailed";

    /// <summary>A request Kestrel could not read.</summary>
    public const string RequestUnreadable = "requestUnreadable";

    /// <summary>A request body over the size limit.</summary>
    public const string BodyTooLarge = "bodyTooLarge";

    /// <summary>Request headers over the size limit.</summary>
    public const string HeadersTooLarge = "headersTooLarge";

    /// <summary>No valid session (bare 401).</summary>
    public const string Unauthorized = "unauthorized";

    /// <summary>A bare 403 from authorization.</summary>
    public const string Forbidden = "forbidden";

    /// <summary>A bare 404, e.g. an unmatched route.</summary>
    public const string NotFound = "notFound";

    /// <summary>A bare 405.</summary>
    public const string MethodNotAllowed = "methodNotAllowed";

    /// <summary>A 429 from the rate limiter.</summary>
    public const string TooManyRequests = "tooManyRequests";

    /// <summary>An unhandled exception (500) or any other server-side failure.</summary>
    public const string ServerError = "serverError";
}

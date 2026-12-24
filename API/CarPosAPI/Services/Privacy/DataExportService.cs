using System.Text.Json;
using CarPosAPI.Data;
using CarPosAPI.Data.Entities;
using CarPosAPI.Dtos;
using CarPosAPI.Options;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;
using NpgsqlTypes;

namespace CarPosAPI.Services.Privacy;

/// <summary>
/// Implements <see cref="IDataExportService"/> by streaming JSON with
/// <see cref="Utf8JsonWriter"/>.
///
/// <b>The rule that matters here is what must never appear.</b> A data export is
/// the one endpoint whose job is to hand over everything, which makes it the one
/// endpoint where a careless projection ships a password hash or a device's sealed
/// private key to whoever asked. The three entities that carry secrets, <c>User</c>,
/// <c>Device</c> and <c>ShareLink</c>, are therefore never written directly: each goes
/// through a dedicated export record that has no field to leak. The rest (positions,
/// connection events, configuration revisions, trips and journeys) hold no secrets at
/// all. <c>DataExportShapeTests</c> pins the
/// records down against the serialised bytes. Keep both when this shape changes.
///
/// Scoped: it holds the request's <see cref="CarPosDbContext"/>.
/// </summary>
internal sealed class DataExportService : IDataExportService
{
    /// <summary>
    /// Identifies the document shape, so a future format change is detectable by
    /// anything that consumed an older export.
    /// </summary>
    private const string ExportFormat = "carpos-user-export/1";

    /// <summary>
    /// How many position rows to write between flushes. The writer buffers, so
    /// without this a long history would sit in memory anyway - which is precisely
    /// what streaming was meant to avoid.
    /// </summary>
    private const int FlushEveryRows = 2000;

    private readonly CarPosDbContext _context;
    private readonly PrivacyOptions _privacy;
    private readonly ILogger<DataExportService> _logger;

    /// <summary>Creates the service.</summary>
    /// <param name="context">Scoped database context.</param>
    /// <param name="privacy">Controller identity, echoed into the document header.</param>
    /// <param name="logger">Structured logger — receives counts and a user id, never data.</param>
    public DataExportService(
        CarPosDbContext context,
        IOptions<PrivacyOptions> privacy,
        ILogger<DataExportService> logger)
    {
        ArgumentNullException.ThrowIfNull(privacy);

        _context = context;
        _privacy = privacy.Value;
        _logger = logger;
    }

    /// <inheritdoc />
    public async Task WriteExportAsync(int userId, Stream destination, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(destination);

        // Indented because a human being is going to open this file and try to read
        // it. The size cost is real but secondary to the document being usable.
        JsonWriterOptions writerOptions = new JsonWriterOptions { Indented = true };

        await using Utf8JsonWriter writer = new Utf8JsonWriter(destination, writerOptions);

        writer.WriteStartObject();

        WriteHeader(writer);
        await WriteProfileAsync(writer, userId, cancellationToken);
        await WriteAliasesAsync(writer, userId, cancellationToken);
        await WriteGrantsAsync(writer, userId, cancellationToken);
        await WriteShareLinksAsync(writer, userId, cancellationToken);
        await WriteInvitationsAsync(writer, userId, cancellationToken);
        await WriteAuthoredConfigurationAsync(writer, userId, cancellationToken);

        long positionCount = await WriteDevicesAndPositionsAsync(writer, userId, cancellationToken);

        writer.WriteEndObject();

        await writer.FlushAsync(cancellationToken);

        _logger.LogInformation(
            "Exported personal data for user {UserId}: {PositionCount} position(s)",
            userId,
            positionCount);
    }

    /// <summary>Writes the document header — what this file is and who produced it.</summary>
    /// <param name="writer">The open JSON writer.</param>
    private void WriteHeader(Utf8JsonWriter writer)
    {
        writer.WriteStartObject("export");
        writer.WriteString("format", ExportFormat);
        writer.WriteString("generatedAtUtc", DateTime.UtcNow);
        writer.WriteString("controller", _privacy.ControllerName);
        writer.WriteString("controllerContact", _privacy.ControllerContactEmail);
        writer.WriteString("currentPrivacyPolicyVersion", _privacy.PolicyVersion);
        writer.WriteString(
            "notice",
            "Everything carPosTracking holds about this account, exported under GDPR Art. 15 and 20. "
            + "The position history and each device's event history (when it went offline and "
            + "why, woke up, started or stopped moving) are complete and uncapped. Each device's "
            + "trips are listed by their start and end time, name and journey only: their "
            + "distances and speeds are worked out from the positions and are not stored. Each "
            + "device's location rules (places whose trips join a journey) are listed in full, "
            + "ended ones included. Secrets - the "
            + "password hash and device "
            + "private keys - are deliberately excluded: they are not personal data to port, and "
            + "copying them out of the system would only weaken it.");
        writer.WriteEndObject();
    }

    /// <summary>Writes the account's own profile row.</summary>
    /// <param name="writer">The open JSON writer.</param>
    /// <param name="userId">The account being exported.</param>
    /// <param name="cancellationToken">Cancels the query.</param>
    private async Task WriteProfileAsync(Utf8JsonWriter writer, int userId, CancellationToken cancellationToken)
    {
        // Note what is absent from the projection: PasswordHash. It is never
        // selected, so it cannot leak however this document is later reshaped.
        UserExportRow? user = await _context.Users
            .AsNoTracking()
            .Where(candidate => candidate.Id == userId)
            .Select(candidate => new UserExportRow(
                candidate.Id,
                candidate.Email,
                candidate.FirstName,
                candidate.LastName,
                candidate.CreatedAt,
                candidate.PrivacyPolicyVersion,
                candidate.PrivacyPolicyAcceptedAt,
                candidate.MapsConsentVersion,
                candidate.MapsConsentGrantedAt))
            .SingleOrDefaultAsync(cancellationToken);

        writer.WriteStartObject("profile");

        if (user is not null)
        {
            writer.WriteNumber("id", user.Id);
            writer.WriteString("email", user.Email);
            writer.WriteString("firstName", user.FirstName);
            writer.WriteString("lastName", user.LastName);
            writer.WriteString("createdAtUtc", user.CreatedAt);
            writer.WriteString("privacyPolicyVersionAccepted", user.PrivacyPolicyVersion);
            WriteNullableDateTime(writer, "privacyPolicyAcceptedAtUtc", user.PrivacyPolicyAcceptedAt);
            writer.WriteString("mapsConsentVersion", user.MapsConsentVersion);
            WriteNullableDateTime(writer, "mapsConsentGrantedAtUtc", user.MapsConsentGrantedAt);
        }

        writer.WriteEndObject();
    }

    /// <summary>Writes the caller's private nicknames for devices.</summary>
    /// <param name="writer">The open JSON writer.</param>
    /// <param name="userId">The account being exported.</param>
    /// <param name="cancellationToken">Cancels the query.</param>
    private async Task WriteAliasesAsync(Utf8JsonWriter writer, int userId, CancellationToken cancellationToken)
    {
        List<DeviceAliasExportRow> aliases = await _context.DeviceAliases
            .AsNoTracking()
            .Where(alias => alias.UserId == userId)
            .Join(
                _context.Devices,
                alias => alias.DeviceId,
                device => device.Id,
                (alias, device) => new DeviceAliasExportRow(device.DeviceId, alias.Alias, alias.UpdatedAt))
            .ToListAsync(cancellationToken);

        writer.WriteStartArray("deviceNicknames");

        foreach (DeviceAliasExportRow alias in aliases)
        {
            writer.WriteStartObject();
            writer.WriteString("deviceId", alias.DeviceId);
            writer.WriteString("nickname", alias.Alias);
            writer.WriteString("updatedAtUtc", alias.UpdatedAt);
            writer.WriteEndObject();
        }

        writer.WriteEndArray();
    }

    /// <summary>
    /// Writes both directions of the sharing graph: what the caller may see, and
    /// what they handed to somebody else.
    /// </summary>
    /// <param name="writer">The open JSON writer.</param>
    /// <param name="userId">The account being exported.</param>
    /// <param name="cancellationToken">Cancels the queries.</param>
    private async Task WriteGrantsAsync(Utf8JsonWriter writer, int userId, CancellationToken cancellationToken)
    {
        List<GrantExportRow> held = await QueryGrantsAsync(
            _context.Accesses.Where(access => access.UserId == userId),
            cancellationToken);

        // Grants this account issued TO other people. Part of the record of what the
        // user did — they typed that address in themselves — and already visible to
        // them in the sharing UI.
        List<GrantExportRow> issued = await QueryGrantsAsync(
            _context.Accesses.Where(access => access.GrantedBy == userId && access.UserId != userId),
            cancellationToken);

        WriteGrantArray(writer, "accessGrantsHeld", held);
        WriteGrantArray(writer, "accessGrantsIssuedToOthers", issued);
    }

    /// <summary>Projects an already-filtered access query into export rows.</summary>
    /// <param name="query">The filtered access query.</param>
    /// <param name="cancellationToken">Cancels the query.</param>
    /// <returns>The projected rows.</returns>
    private async Task<List<GrantExportRow>> QueryGrantsAsync(
        IQueryable<Access> query,
        CancellationToken cancellationToken)
    {
        return await query
            .AsNoTracking()
            .Join(
                _context.Devices,
                access => access.DeviceId,
                device => device.Id,
                (access, device) => new GrantExportRow(
                    device.DeviceId,
                    access.UserId,
                    access.GrantedBy,
                    access.IsActive,
                    access.DateRegistration,
                    access.CanRead,
                    access.CanDelete,
                    access.CanShare,
                    access.CanModifySettings))
            .ToListAsync(cancellationToken);
    }

    /// <summary>Writes one named array of access grants.</summary>
    /// <param name="writer">The open JSON writer.</param>
    /// <param name="propertyName">Name of the JSON array.</param>
    /// <param name="grants">The rows to write.</param>
    private static void WriteGrantArray(
        Utf8JsonWriter writer,
        string propertyName,
        List<GrantExportRow> grants)
    {
        writer.WriteStartArray(propertyName);

        foreach (GrantExportRow grant in grants)
        {
            writer.WriteStartObject();
            writer.WriteString("deviceId", grant.DeviceId);
            writer.WriteNumber("userId", grant.UserId);

            if (grant.GrantedBy.HasValue)
            {
                writer.WriteNumber("grantedByUserId", grant.GrantedBy.Value);
            }
            else
            {
                writer.WriteNull("grantedByUserId");
            }

            writer.WriteBoolean("isActive", grant.IsActive);
            writer.WriteString("grantedAtUtc", grant.GrantedAt);
            writer.WriteBoolean("canRead", grant.CanRead);
            writer.WriteBoolean("canDelete", grant.CanDelete);
            writer.WriteBoolean("canShare", grant.CanShare);
            writer.WriteBoolean("canModifySettings", grant.CanModifySettings);
            writer.WriteEndObject();
        }

        writer.WriteEndArray();
    }

    /// <summary>
    /// Writes the temporary share links this account created.
    ///
    /// They belong in an Art. 15 export because they are a record of disclosure:
    /// this account made somebody's movements visible to a person outside the
    /// system, for a stated window, and that is exactly the kind of fact a data
    /// subject is entitled to see. What is <em>not</em> here is who opened them —
    /// this system stores no address, agent or identity for a share visitor, so the
    /// counters below are the whole of what was ever recorded.
    /// </summary>
    /// <param name="writer">The open JSON writer.</param>
    /// <param name="userId">The account being exported.</param>
    /// <param name="cancellationToken">Cancels the query.</param>
    private async Task WriteShareLinksAsync(Utf8JsonWriter writer, int userId, CancellationToken cancellationToken)
    {
        // The device is read through the navigation so the export names the MQTT
        // identity rather than an internal Guid, as the grant and nickname projections
        // do. The three secret columns are not selected.
        //
        // Sorted BEFORE the projection, here and in every query below: EF cannot see
        // through a record's constructor, so ordering by a property of the finished row
        // is untranslatable and throws - which once failed the export for everybody.
        List<ShareLinkExportRow> links = await _context.ShareLinks
            .AsNoTracking()
            .Where(link => link.CreatedByUserId == userId)
            .OrderByDescending(link => link.CreatedAt)
            .Select(link => new ShareLinkExportRow(
                link.Device!.DeviceId,
                link.Label,
                link.ValidFrom,
                link.ValidUntil,
                link.Scope == ShareScope.FullTrack ? ShareScopeNames.FullTrack : ShareScopeNames.LatestOnly,
                link.IncludeSpeed,
                link.IncludeBattery,
                link.CreatedAt,
                link.RevokedAt,
                link.SuccessfulRedeems,
                link.LastAccessedAt,
                link.RequireBluetooth,
                link.BluetoothDevices.Select(choice => choice.BluetoothDeviceId).ToList(),
                link.Zone))
            .ToListAsync(cancellationToken);

        writer.WriteStartArray("shareLinksCreated");

        foreach (ShareLinkExportRow link in links)
        {
            writer.WriteStartObject();
            writer.WriteString("deviceId", link.DeviceId);
            writer.WriteString("label", link.Label);
            writer.WriteString("validFromUtc", link.ValidFrom);
            writer.WriteString("validUntilUtc", link.ValidUntil);
            writer.WriteString("scope", link.Scope);
            writer.WriteBoolean("includeSpeed", link.IncludeSpeed);
            writer.WriteBoolean("includeBattery", link.IncludeBattery);
            writer.WriteString("createdAtUtc", link.CreatedAt);

            if (link.RevokedAt.HasValue)
            {
                writer.WriteString("revokedAtUtc", link.RevokedAt.Value);
            }
            else
            {
                writer.WriteNull("revokedAtUtc");
            }

            writer.WriteNumber("timesOpened", link.SuccessfulRedeems);

            if (link.LastAccessedAt.HasValue)
            {
                writer.WriteString("lastOpenedAtUtc", link.LastAccessedAt.Value);
            }
            else
            {
                writer.WriteNull("lastOpenedAtUtc");
            }

            WriteShareConditions(writer, link);

            writer.WriteEndObject();
        }

        writer.WriteEndArray();
    }

    /// <summary>
    /// Writes a link's two optional conditions: null where it has none. The zone is a place
    /// this person drew on a map, so it is exported corner by corner.
    /// </summary>
    /// <param name="writer">The open JSON writer, inside the link's object.</param>
    /// <param name="link">The link.</param>
    private static void WriteShareConditions(Utf8JsonWriter writer, ShareLinkExportRow link)
    {
        if (link.RequireBluetooth)
        {
            writer.WriteStartArray("onlyWithBluetoothDeviceIds");

            foreach (Guid bluetoothDeviceId in link.BluetoothDeviceIds)
            {
                writer.WriteStringValue(bluetoothDeviceId);
            }

            writer.WriteEndArray();
        }
        else
        {
            writer.WriteNull("onlyWithBluetoothDeviceIds");
        }

        if (link.Zone.HasValue)
        {
            writer.WriteStartArray("onlyInsideZone");

            foreach (NpgsqlPoint corner in link.Zone.Value)
            {
                writer.WriteStartObject();
                writer.WriteNumber("latitude", corner.Y);
                writer.WriteNumber("longitude", corner.X);
                writer.WriteEndObject();
            }

            writer.WriteEndArray();
        }
        else
        {
            writer.WriteNull("onlyInsideZone");
        }
    }

    /// <summary>
    /// Writes the open invitations the caller made to share a device with another
    /// account — what was offered, on which device, and until when. No part of any
    /// link: see <see cref="AccessInvitationExportRow"/>.
    /// </summary>
    /// <param name="writer">The open JSON writer.</param>
    /// <param name="userId">The account being exported.</param>
    /// <param name="cancellationToken">Cancels the query.</param>
    private async Task WriteInvitationsAsync(Utf8JsonWriter writer, int userId, CancellationToken cancellationToken)
    {
        // Names the device by its MQTT identity, as the share-link projection does. The
        // token columns are not selected.
        List<AccessInvitationExportRow> invitations = await _context.AccessInvitations
            .AsNoTracking()
            .Where(invitation => invitation.CreatedByUserId == userId)
            .OrderByDescending(invitation => invitation.CreatedAt)
            .Select(invitation => new AccessInvitationExportRow(
                invitation.Device!.DeviceId,
                invitation.CanDelete,
                invitation.CanShare,
                invitation.CanModifySettings,
                invitation.CreatedAt,
                invitation.ExpiresAt))
            .ToListAsync(cancellationToken);

        writer.WriteStartArray("invitationsMade");

        foreach (AccessInvitationExportRow invitation in invitations)
        {
            writer.WriteStartObject();
            writer.WriteString("deviceId", invitation.DeviceId);
            writer.WriteBoolean("canDelete", invitation.CanDelete);
            writer.WriteBoolean("canShare", invitation.CanShare);
            writer.WriteBoolean("canModifySettings", invitation.CanModifySettings);
            writer.WriteString("createdAtUtc", invitation.CreatedAt);
            writer.WriteString("expiresAtUtc", invitation.ExpiresAt);
            writer.WriteEndObject();
        }

        writer.WriteEndArray();
    }

    /// <summary>
    /// Writes the configuration the caller authored: sampling profiles, each with the
    /// weekly schedule rules that select it, and the revision history entries stamped
    /// with their id. A rule records no author of its own, so it follows its profile.
    /// </summary>
    /// <param name="writer">The open JSON writer.</param>
    /// <param name="userId">The account being exported.</param>
    /// <param name="cancellationToken">Cancels the queries.</param>
    private async Task WriteAuthoredConfigurationAsync(
        Utf8JsonWriter writer,
        int userId,
        CancellationToken cancellationToken)
    {
        // Sampling policy is personal data by implication: it says how closely, and
        // on what weekly pattern, a vehicle is watched.
        List<DeviceConfigProfile> profiles = await _context.DeviceConfigProfiles
            .AsNoTracking()
            .Where(profile => profile.CreatedByUserId == userId)
            .OrderBy(profile => profile.CreatedAt)
            .ToListAsync(cancellationToken);

        // One query for all profiles rather than one per profile, in the order the
        // schedule evaluates them.
        List<DeviceConfigScheduleRule> scheduleRules = await _context.DeviceConfigScheduleRules
            .AsNoTracking()
            .Where(rule => _context.DeviceConfigProfiles.Any(
                profile => profile.Id == rule.ProfileId && profile.CreatedByUserId == userId))
            .OrderBy(rule => rule.Priority)
            .ThenBy(rule => rule.CreatedAt)
            .ToListAsync(cancellationToken);

        ILookup<Guid, DeviceConfigScheduleRule> rulesByProfile = scheduleRules.ToLookup(rule => rule.ProfileId);

        writer.WriteStartArray("configurationProfilesAuthored");

        foreach (DeviceConfigProfile profile in profiles)
        {
            writer.WriteStartObject();
            writer.WriteString("name", profile.Name);
            writer.WriteNumber("scheduleSlot", profile.ScheduleSlot);
            writer.WriteNumber("intervalSeconds", profile.IntervalSeconds);
            writer.WriteBoolean("sleepBetween", profile.SleepBetween);
            writer.WriteNumber("fixTimeoutSeconds", profile.FixTimeoutSeconds);
            writer.WriteNumber("queueMaxFixes", profile.QueueMaxFixes);
            writer.WriteNumber("retryIntervalHours", profile.RetryIntervalHours);
            writer.WriteNumber("retryMaxAgeHours", profile.RetryMaxAgeHours);
            writer.WriteNumber("configCheckSeconds", profile.ConfigCheckSeconds);
            writer.WriteBoolean("motionEnabled", profile.MotionEnabled);
            writer.WriteNumber("motionThresholdMg", profile.MotionThresholdMg);
            writer.WriteNumber("motionSpeedKmph", profile.MotionSpeedKmph);
            writer.WriteNumber("motionWakeWaitSeconds", profile.MotionWakeWaitSeconds);
            writer.WriteNumber("motionStopWaitSeconds", profile.MotionStopWaitSeconds);
            writer.WriteNumber("movingIntervalSeconds", profile.MovingIntervalSeconds);
            writer.WriteBoolean("movingSleepBetween", profile.MovingSleepBetween);
            writer.WriteNumber("movingFixTimeoutSeconds", profile.MovingFixTimeoutSeconds);
            writer.WriteBoolean("bluetoothEnabled", profile.BluetoothEnabled);
            writer.WriteNumber("bluetoothIntervalSeconds", profile.BluetoothIntervalSeconds);
            writer.WriteNumber("bluetoothSearchSeconds", profile.BluetoothSearchSeconds);
            writer.WriteString("createdAtUtc", profile.CreatedAt);
            writer.WriteString("updatedAtUtc", profile.UpdatedAt);
            WriteScheduleRules(writer, rulesByProfile[profile.Id]);
            writer.WriteEndObject();
        }

        writer.WriteEndArray();

        List<DeviceConfigVersion> revisions = await _context.DeviceConfigVersions
            .AsNoTracking()
            .Where(revision => revision.CreatedByUserId == userId)
            .OrderBy(revision => revision.CreatedAt)
            .ToListAsync(cancellationToken);

        writer.WriteStartArray("configurationRevisionsAuthored");

        foreach (DeviceConfigVersion revision in revisions)
        {
            writer.WriteStartObject();
            writer.WriteNumber("version", revision.Version);
            writer.WriteNumber("intervalSeconds", revision.IntervalSeconds);
            writer.WriteBoolean("sleepBetween", revision.SleepBetween);
            writer.WriteNumber("fixTimeoutSeconds", revision.FixTimeoutSeconds);
            writer.WriteNumber("queueMaxFixes", revision.QueueMaxFixes);
            writer.WriteNumber("retryIntervalHours", revision.RetryIntervalHours);
            writer.WriteNumber("retryMaxAgeHours", revision.RetryMaxAgeHours);
            writer.WriteNumber("configCheckSeconds", revision.ConfigCheckSeconds);
            writer.WriteBoolean("motionEnabled", revision.MotionEnabled);
            writer.WriteNumber("motionThresholdMg", revision.MotionThresholdMg);
            writer.WriteNumber("motionSpeedKmph", revision.MotionSpeedKmph);
            writer.WriteNumber("motionWakeWaitSeconds", revision.MotionWakeWaitSeconds);
            writer.WriteNumber("motionStopWaitSeconds", revision.MotionStopWaitSeconds);
            writer.WriteNumber("movingIntervalSeconds", revision.MovingIntervalSeconds);
            writer.WriteBoolean("movingSleepBetween", revision.MovingSleepBetween);
            writer.WriteNumber("movingFixTimeoutSeconds", revision.MovingFixTimeoutSeconds);
            writer.WriteBoolean("bluetoothEnabled", revision.BluetoothEnabled);
            writer.WriteNumber("bluetoothIntervalSeconds", revision.BluetoothIntervalSeconds);
            writer.WriteNumber("bluetoothSearchSeconds", revision.BluetoothSearchSeconds);
            writer.WriteString("source", revision.Source.ToString());
            writer.WriteString("createdAtUtc", revision.CreatedAt);
            writer.WriteEndObject();
        }

        writer.WriteEndArray();
    }

    /// <summary>Writes the weekly schedule rules of one profile into its open object.</summary>
    /// <param name="writer">The open JSON writer, positioned inside a profile object.</param>
    /// <param name="rules">The profile's rules, in the order they are evaluated.</param>
    private static void WriteScheduleRules(Utf8JsonWriter writer, IEnumerable<DeviceConfigScheduleRule> rules)
    {
        writer.WriteStartArray("scheduleRules");

        foreach (DeviceConfigScheduleRule rule in rules)
        {
            writer.WriteStartObject();

            // Weekday names rather than the stored bit mask: a person reads this file,
            // and nothing in it would say that bit 0 is Sunday.
            writer.WriteStartArray("daysUtc");
            foreach (DayOfWeek day in Enum.GetValues<DayOfWeek>())
            {
                if ((rule.DaysMaskUtc & (1 << (int)day)) != 0)
                {
                    writer.WriteStringValue(day.ToString());
                }
            }

            writer.WriteEndArray();
            writer.WriteNumber("startMinuteUtc", rule.StartMinuteUtc);
            writer.WriteNumber("durationMinutes", rule.DurationMinutes);
            writer.WriteNumber("priority", rule.Priority);
            writer.WriteBoolean("isEnabled", rule.IsEnabled);
            writer.WriteString("createdAtUtc", rule.CreatedAt);
            writer.WriteEndObject();
        }

        writer.WriteEndArray();
    }

    /// <summary>
    /// Writes every device the caller may read, each with its complete position
    /// history.
    ///
    /// The positions are streamed one row at a time with
    /// <see cref="IQueryable"/>.<c>AsAsyncEnumerable</c> rather than materialised:
    /// this is the only place in the application that deliberately reads an unbounded
    /// number of position rows, and buffering a year of fixes to hand out a copy of
    /// them would be a self-inflicted outage.
    /// </summary>
    /// <param name="writer">The open JSON writer.</param>
    /// <param name="userId">The account being exported.</param>
    /// <param name="cancellationToken">Cancels the queries and the write.</param>
    /// <returns>How many position rows were written, for the log line.</returns>
    private async Task<long> WriteDevicesAndPositionsAsync(
        Utf8JsonWriter writer,
        int userId,
        CancellationToken cancellationToken)
    {
        // The device list is small and is read first, in full: streaming positions
        // per device below means a second reader on the same connection, which Npgsql
        // does not allow while this query is still open.
        List<DeviceExportRow> devices = await _context.Accesses
            .AsNoTracking()
            .Where(access => access.UserId == userId && access.IsActive && access.CanRead)
            .OrderBy(access => access.Device!.DeviceId)
            .Select(access => new DeviceExportRow(
                access.Device!.Id,
                access.Device.DeviceId,
                access.Device.DisplayName,
                access.Device.IsActive,
                access.Device.CreatedAt,
                access.Device.LastSeenAt,
                access.Device.LastOnlineAt,
                access.Device.TrackingDeclarationAcceptedAt))
            .ToListAsync(cancellationToken);

        long total = 0;

        writer.WriteStartArray("devices");

        foreach (DeviceExportRow device in devices)
        {
            writer.WriteStartObject();
            writer.WriteString("deviceId", device.DeviceId);
            writer.WriteString("displayName", device.DisplayName);
            writer.WriteBoolean("isActive", device.IsActive);
            writer.WriteString("registeredAtUtc", device.CreatedAt);
            WriteNullableDateTime(writer, "lastSeenAtUtc", device.LastSeenAt);
            WriteNullableDateTime(writer, "lastOnlineAtUtc", device.LastOnlineAt);
            WriteNullableDateTime(
                writer,
                "trackingDeclarationAcceptedAtUtc",
                device.TrackingDeclarationAcceptedAt);

            total += await WritePositionsAsync(writer, device.RowId, cancellationToken);
            await WriteStatusEventsAsync(writer, device.RowId, cancellationToken);
            await WriteTripsAsync(writer, device.RowId, cancellationToken);
            await WriteBluetoothAsync(writer, device.RowId, userId, cancellationToken);

            writer.WriteEndObject();
        }

        writer.WriteEndArray();

        return total;
    }

    /// <summary>Streams one device's whole position history into the open object.</summary>
    /// <param name="writer">The open JSON writer, positioned inside a device object.</param>
    /// <param name="deviceRowId">Internal device id to filter on.</param>
    /// <param name="cancellationToken">Cancels the query and the write.</param>
    /// <returns>How many rows were written.</returns>
    private async Task<long> WritePositionsAsync(
        Utf8JsonWriter writer,
        Guid deviceRowId,
        CancellationToken cancellationToken)
    {
        long written = 0;

        writer.WriteStartArray("positions");

        IAsyncEnumerable<Position> stream = _context.Positions
            .AsNoTracking()
            .Where(position => position.DeviceId == deviceRowId)
            .OrderBy(position => position.FixTime)
            .AsAsyncEnumerable();

        await foreach (Position position in stream.WithCancellation(cancellationToken))
        {
            writer.WriteStartObject();
            writer.WriteString("fixTimeUtc", position.FixTime);
            writer.WriteString("receivedAtUtc", position.ReceivedAt);
            writer.WriteNumber("latitude", position.Latitude);
            writer.WriteNumber("longitude", position.Longitude);
            writer.WriteNumber("speedKmph", position.SpeedKmph);
            writer.WriteNumber("altitudeMeters", position.AltitudeMeters);
            WriteNullableInt(writer, "batteryPct", position.BatteryPct);
            WriteNullableDouble(writer, "accelXG", position.AccelXG);
            WriteNullableDouble(writer, "accelYG", position.AccelYG);
            WriteNullableDouble(writer, "accelZG", position.AccelZG);
            writer.WriteEndObject();

            written++;

            // The writer buffers; without periodic flushes a long history would be
            // held in memory anyway, which is the thing streaming was meant to avoid.
            if (written % FlushEveryRows == 0)
            {
                await writer.FlushAsync(cancellationToken);
            }
        }

        writer.WriteEndArray();

        return written;
    }

    /// <summary>
    /// Streams one device's whole event history — every time it went offline and why,
    /// every notable restart, every wake and every motion step — into the open object, in
    /// the order it happened. Streamed and flushed like the positions, and for the same
    /// reason: a device that sleeps between reports logs several of these per report, so
    /// the history can be longer than the trail.
    /// </summary>
    /// <param name="writer">The open JSON writer, positioned inside a device object.</param>
    /// <param name="deviceRowId">Internal device id to filter on.</param>
    /// <param name="cancellationToken">Cancels the query and the write.</param>
    /// <returns>Completes when the array is written.</returns>
    private async Task WriteStatusEventsAsync(
        Utf8JsonWriter writer,
        Guid deviceRowId,
        CancellationToken cancellationToken)
    {
        long written = 0;

        writer.WriteStartArray("statusEvents");

        IAsyncEnumerable<DeviceEvent> stream = _context.DeviceEvents
            .AsNoTracking()
            .Where(deviceEvent => deviceEvent.DeviceId == deviceRowId)
            .OrderBy(deviceEvent => deviceEvent.OccurredAt)
            .ThenBy(deviceEvent => deviceEvent.Id)
            .AsAsyncEnumerable();

        await foreach (DeviceEvent deviceEvent in stream.WithCancellation(cancellationToken))
        {
            writer.WriteStartObject();
            writer.WriteString("occurredAtUtc", deviceEvent.OccurredAt);
            writer.WriteString("receivedAtUtc", deviceEvent.ReceivedAt);
            WriteNullableDateTime(writer, "deviceTimeUtc", deviceEvent.DeviceTime);
            writer.WriteString("kind", deviceEvent.Kind);
            writer.WriteString("reason", deviceEvent.Reason);
            writer.WriteString("severity", deviceEvent.Severity);
            WriteNullableInt(writer, "batteryPct", deviceEvent.BatteryPct);
            WriteNullableInt(writer, "sleepSeconds", deviceEvent.SleepSeconds);
            writer.WriteString("detail", deviceEvent.Detail);
            writer.WriteString("subjectName", deviceEvent.SubjectName);
            writer.WriteString("previousName", deviceEvent.PreviousName);
            writer.WriteEndObject();

            written++;
            if (written % FlushEveryRows == 0)
            {
                await writer.FlushAsync(cancellationToken);
            }
        }

        writer.WriteEndArray();
    }

    /// <summary>
    /// Writes one device's known Bluetooth devices and every search for them. Who added a
    /// device is reduced to "you or somebody else": a co-user's name is their data, not the
    /// requester's. There is no key and no address to leave out - this server has neither.
    /// </summary>
    /// <param name="writer">The open JSON writer, positioned inside a device object.</param>
    /// <param name="deviceRowId">Internal device id to filter on.</param>
    /// <param name="userId">The account being exported.</param>
    /// <param name="cancellationToken">Cancels the queries and the write.</param>
    /// <returns>Completes when both arrays are written.</returns>
    private async Task WriteBluetoothAsync(
        Utf8JsonWriter writer,
        Guid deviceRowId,
        int userId,
        CancellationToken cancellationToken)
    {
        List<BluetoothDeviceExportRow> devices = await _context.BluetoothDevices
            .AsNoTracking()
            .Where(device => device.DeviceId == deviceRowId)
            .OrderBy(device => device.AddedAt)
            .Select(device => new BluetoothDeviceExportRow(
                device.Id,
                device.Name,
                device.Category,
                device.Protection,
                device.AddedAt,
                device.AddedByUserId == userId,
                device.RemovedAt))
            .ToListAsync(cancellationToken);

        writer.WriteStartArray("knownBluetoothDevices");

        foreach (BluetoothDeviceExportRow device in devices)
        {
            writer.WriteStartObject();
            writer.WriteString("id", device.Id);
            writer.WriteString("name", device.Name);
            writer.WriteString("category", device.Category);
            writer.WriteString("protection", device.Protection);
            writer.WriteString("addedAtUtc", device.AddedAt);
            writer.WriteBoolean("addedByYou", device.AddedByYou);
            WriteNullableDateTime(writer, "removedAtUtc", device.RemovedAt);
            writer.WriteEndObject();
        }

        writer.WriteEndArray();

        long written = 0;

        writer.WriteStartArray("bluetoothSearches");

        IAsyncEnumerable<BluetoothSearchExportRow> stream = _context.BluetoothSearches
            .AsNoTracking()
            .Where(search => search.DeviceId == deviceRowId)
            .OrderBy(search => search.OccurredAt)
            .ThenBy(search => search.Id)
            .Select(search => new BluetoothSearchExportRow(
                search.OccurredAt,
                search.Trigger,
                search.Sightings.Select(sighting => sighting.BluetoothDeviceId).ToList()))
            .AsAsyncEnumerable();

        await foreach (BluetoothSearchExportRow search in stream.WithCancellation(cancellationToken))
        {
            writer.WriteStartObject();
            writer.WriteString("occurredAtUtc", search.OccurredAt);
            writer.WriteString("trigger", search.Trigger);
            writer.WriteStartArray("foundDeviceIds");
            foreach (Guid found in search.FoundDeviceIds)
            {
                writer.WriteStringValue(found);
            }

            writer.WriteEndArray();
            writer.WriteEndObject();

            written++;
            if (written % FlushEveryRows == 0)
            {
                await writer.FlushAsync(cancellationToken);
            }
        }

        writer.WriteEndArray();
    }

    /// <summary>
    /// Writes what is stored about one device's trips into the open object: its
    /// trip-detection thresholds when they differ from the defaults, its journeys, its
    /// location rules (ended ones included), and its trips — each trip only as its start
    /// and end time, its name and where it was placed by hand. A trip's figures are
    /// derived from the positions above and are not stored, so there is nothing more to
    /// hand over. Trips are streamed and flushed like the positions: a long history holds
    /// thousands.
    /// </summary>
    /// <param name="writer">The open JSON writer, positioned inside a device object.</param>
    /// <param name="deviceRowId">Internal device id to filter on.</param>
    /// <param name="cancellationToken">Cancels the queries and the write.</param>
    /// <returns>Completes when the four properties are written.</returns>
    private async Task WriteTripsAsync(
        Utf8JsonWriter writer,
        Guid deviceRowId,
        CancellationToken cancellationToken)
    {
        TripSettingsExportRow? settings = await _context.DeviceTripSettings
            .AsNoTracking()
            .Where(candidate => candidate.DeviceId == deviceRowId)
            .Select(candidate => new TripSettingsExportRow(
                candidate.MinStopSeconds,
                candidate.StopRadiusMeters,
                candidate.MinTripDistanceMeters,
                candidate.UpdatedAt))
            .SingleOrDefaultAsync(cancellationToken);

        if (settings is null)
        {
            writer.WriteNull("tripDetectionSettings");
        }
        else
        {
            writer.WriteStartObject("tripDetectionSettings");
            writer.WriteNumber("minStopSeconds", settings.MinStopSeconds);
            writer.WriteNumber("stopRadiusMeters", settings.StopRadiusMeters);
            writer.WriteNumber("minTripDistanceMeters", settings.MinTripDistanceMeters);
            writer.WriteString("updatedAtUtc", settings.UpdatedAt);
            writer.WriteEndObject();
        }

        List<JourneyExportRow> journeys = await _context.Journeys
            .AsNoTracking()
            .Where(journey => journey.DeviceId == deviceRowId)
            .OrderBy(journey => journey.CreatedAt)
            .Select(journey => new JourneyExportRow(
                journey.Id,
                journey.ParentId,
                journey.Name,
                journey.RangeFrom,
                journey.RangeTo,
                journey.CreatedAt,
                journey.UpdatedAt))
            .ToListAsync(cancellationToken);

        writer.WriteStartArray("journeys");

        foreach (JourneyExportRow journey in journeys)
        {
            writer.WriteStartObject();
            writer.WriteString("id", journey.Id);
            WriteNullableGuid(writer, "parentId", journey.ParentId);
            writer.WriteString("name", journey.Name);
            WriteNullableDateTime(writer, "rangeFromUtc", journey.RangeFrom);
            WriteNullableDateTime(writer, "rangeToUtc", journey.RangeTo);
            writer.WriteString("createdAtUtc", journey.CreatedAt);
            writer.WriteString("updatedAtUtc", journey.UpdatedAt);
            writer.WriteEndObject();
        }

        writer.WriteEndArray();

        List<LocationRuleExportRow> rules = await _context.JourneyLocationRules
            .AsNoTracking()
            .Where(rule => rule.DeviceId == deviceRowId)
            .OrderBy(rule => rule.CreatedAt)
            .Select(rule => new LocationRuleExportRow(
                rule.Id,
                rule.JourneyId,
                rule.Name,
                rule.Latitude,
                rule.Longitude,
                rule.RadiusMeters,
                rule.MatchStart,
                rule.MatchEnd,
                rule.ValidFrom,
                rule.EndedAt,
                rule.EndReason,
                rule.CreatedAt,
                rule.UpdatedAt))
            .ToListAsync(cancellationToken);

        writer.WriteStartArray("locationRules");

        foreach (LocationRuleExportRow rule in rules)
        {
            writer.WriteStartObject();
            writer.WriteString("id", rule.Id);
            WriteNullableGuid(writer, "journeyId", rule.JourneyId);
            writer.WriteString("name", rule.Name);
            writer.WriteNumber("latitude", rule.Latitude);
            writer.WriteNumber("longitude", rule.Longitude);
            writer.WriteNumber("radiusMeters", rule.RadiusMeters);
            writer.WriteBoolean("matchStart", rule.MatchStart);
            writer.WriteBoolean("matchEnd", rule.MatchEnd);
            writer.WriteString("validFromUtc", rule.ValidFrom);
            WriteNullableDateTime(writer, "endedAtUtc", rule.EndedAt);
            writer.WriteString("endReason", rule.EndReason);
            writer.WriteString("createdAtUtc", rule.CreatedAt);
            writer.WriteString("updatedAtUtc", rule.UpdatedAt);
            writer.WriteEndObject();
        }

        writer.WriteEndArray();

        long written = 0;

        writer.WriteStartArray("trips");

        IAsyncEnumerable<TripExportRow> stream = _context.Trips
            .AsNoTracking()
            .Where(trip => trip.DeviceId == deviceRowId)
            .OrderBy(trip => trip.StartTime)
            .Select(trip => new TripExportRow(trip.Id, trip.StartTime, trip.EndTime, trip.JourneyId, trip.JourneyPinned, trip.Name))
            .AsAsyncEnumerable();

        await foreach (TripExportRow trip in stream.WithCancellation(cancellationToken))
        {
            writer.WriteStartObject();
            writer.WriteNumber("id", trip.Id);
            writer.WriteString("startTimeUtc", trip.StartTime);
            WriteNullableDateTime(writer, "endTimeUtc", trip.EndTime);
            WriteNullableGuid(writer, "journeyId", trip.JourneyId);
            writer.WriteBoolean("journeyPlacedByHand", trip.JourneyPinned);
            writer.WriteString("name", trip.Name);
            writer.WriteEndObject();

            written++;
            if (written % FlushEveryRows == 0)
            {
                await writer.FlushAsync(cancellationToken);
            }
        }

        writer.WriteEndArray();
    }

    /// <summary>Writes a nullable id, as a value or an explicit null.</summary>
    /// <param name="writer">The open JSON writer.</param>
    /// <param name="propertyName">Name of the JSON property.</param>
    /// <param name="value">The id, or null.</param>
    private static void WriteNullableGuid(Utf8JsonWriter writer, string propertyName, Guid? value)
    {
        if (value.HasValue)
        {
            writer.WriteString(propertyName, value.Value);
        }
        else
        {
            writer.WriteNull(propertyName);
        }
    }

    /// <summary>Writes a nullable timestamp, as a value or an explicit null.</summary>
    /// <param name="writer">The open JSON writer.</param>
    /// <param name="propertyName">Name of the JSON property.</param>
    /// <param name="value">The timestamp, or null.</param>
    private static void WriteNullableDateTime(Utf8JsonWriter writer, string propertyName, DateTime? value)
    {
        if (value.HasValue)
        {
            writer.WriteString(propertyName, value.Value);
        }
        else
        {
            writer.WriteNull(propertyName);
        }
    }

    /// <summary>Writes a nullable integer, as a value or an explicit null.</summary>
    /// <param name="writer">The open JSON writer.</param>
    /// <param name="propertyName">Name of the JSON property.</param>
    /// <param name="value">The number, or null.</param>
    private static void WriteNullableInt(Utf8JsonWriter writer, string propertyName, int? value)
    {
        if (value.HasValue)
        {
            writer.WriteNumber(propertyName, value.Value);
        }
        else
        {
            writer.WriteNull(propertyName);
        }
    }

    /// <summary>Writes a nullable double, as a value or an explicit null.</summary>
    /// <param name="writer">The open JSON writer.</param>
    /// <param name="propertyName">Name of the JSON property.</param>
    /// <param name="value">The number, or null.</param>
    private static void WriteNullableDouble(Utf8JsonWriter writer, string propertyName, double? value)
    {
        if (value.HasValue)
        {
            writer.WriteNumber(propertyName, value.Value);
        }
        else
        {
            writer.WriteNull(propertyName);
        }
    }
}

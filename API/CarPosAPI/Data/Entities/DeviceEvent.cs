namespace CarPosAPI.Data.Entities;

/// <summary>
/// One entry in a device's history: it went offline (and why), it came back from a
/// reset worth knowing about, it woke from deep sleep, its motion-wake state machine
/// moved on (checking, moving, parked), it searched for known Bluetooth devices, or
/// somebody changed the list of those. Written by the status ingest
/// (<see cref="Services.Ingest.DeviceStatusWriter"/>) from the device's own status
/// messages and its Last Will, and by <c>Services.Bluetooth</c> for the list changes;
/// read by the dashboard's Events tab and status badge.
/// Mapped by <see cref="Configurations.DeviceEventConfiguration"/>.
///
/// <para>
/// <b>Kind, reason and severity are strings, not enums</b> — a deliberate exception to
/// the int-enum convention <see cref="ShareScope"/> follows. These three ARE the wire
/// vocabulary (<see cref="Dtos.DeviceEventKindNames"/> and friends), stored exactly as
/// the dashboard receives them, so the read side projects them straight into DTOs inside
/// the device-list query without a mapping EF would have to translate. The database
/// pins each to its vocabulary with a CHECK constraint, so a free-text column this is
/// not.
/// </para>
/// </summary>
public sealed class DeviceEvent
{
    /// <summary>Surrogate key (bigint identity) — also the stable order within one instant.</summary>
    public long Id { get; set; }

    /// <summary>Owning device (FK, delete restricted — the history outlives nothing).</summary>
    public Guid DeviceId { get; set; }

    /// <summary>Navigation to the owning device.</summary>
    public Device? Device { get; set; }

    /// <summary>When the server received the message (UTC).</summary>
    public DateTime ReceivedAt { get; set; }

    /// <summary>The device's own clock at the time (UTC), when it trusted one.</summary>
    public DateTime? DeviceTime { get; set; }

    /// <summary>
    /// When it happened (UTC) — the event's time, which the history is ordered and
    /// filtered by. Normally <see cref="ReceivedAt"/>: a live message is published at the
    /// moment it describes, and the server's clock is the one every other timestamp
    /// shares. Only a message that plainly sat on the device's SD card — its
    /// <see cref="DeviceTime"/> well before the receive time — keeps the device's clock,
    /// because that is the only record of when it happened. Set once, by
    /// <see cref="Services.Ingest.DeviceStatusWriter"/>.
    /// </summary>
    public DateTime OccurredAt { get; set; }

    /// <summary><see cref="Dtos.DeviceEventKindNames"/> — offline, restart, wake, motion or bluetooth.</summary>
    public string Kind { get; set; } = string.Empty;

    /// <summary><see cref="Dtos.DeviceEventReasonNames"/>.</summary>
    public string Reason { get; set; } = string.Empty;

    /// <summary><see cref="Dtos.DeviceEventSeverityNames"/>, decided server-side.</summary>
    public string Severity { get; set; } = string.Empty;

    /// <summary>
    /// The battery percent the device last knew, or null. 0 is the charging sentinel,
    /// exactly as in <see cref="Position.BatteryPct"/>. CHECK-constrained to [0, 100].
    /// </summary>
    public int? BatteryPct { get; set; }

    /// <summary>
    /// How long the device expected to be away, in seconds, or null when it did not
    /// say. Lets the dashboard show when to expect it back — and notice when it is late.
    /// </summary>
    public int? SleepSeconds { get; set; }

    /// <summary>A short machine code qualifying an error (e.g. <c>gnss_init</c>), or null.</summary>
    public string? Detail { get; set; }

    /// <summary>
    /// Who did it (FK), for the entries a person causes - a Bluetooth device added, renamed
    /// or removed. Null for everything the tracker reports, and once that account is erased.
    /// </summary>
    public int? ActorUserId { get; set; }

    /// <summary>Navigation to the person who did it.</summary>
    public User? Actor { get; set; }

    /// <summary>
    /// The name of the Bluetooth device the entry is about, as it was at the time - a log
    /// must not rewrite itself when the device is renamed later.
    /// </summary>
    public string? SubjectName { get; set; }

    /// <summary>For a rename, the name before it.</summary>
    public string? PreviousName { get; set; }
}

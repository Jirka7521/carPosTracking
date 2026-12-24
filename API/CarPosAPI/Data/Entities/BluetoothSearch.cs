namespace CarPosAPI.Data.Entities;

/// <summary>
/// One search a tracker made for its known Bluetooth devices, successful or not. The row
/// behind a trip's "who was in the car" and behind the "no known device" alert. Mapped by
/// <see cref="Configurations.BluetoothSearchConfiguration"/>.
///
/// <para>
/// Beside, not inside, the <see cref="DeviceEvent"/> that puts the search into the event
/// log: the log row says it happened, this one holds what the trips compute with. It goes
/// when the event goes, so erasing a time range erases both.
/// </para>
/// </summary>
public sealed class BluetoothSearch
{
    /// <summary>Surrogate key (bigint identity).</summary>
    public long Id { get; set; }

    /// <summary>The tracker that searched (FK).</summary>
    public Guid DeviceId { get; set; }

    /// <summary>Navigation to the tracker.</summary>
    public Device? Device { get; set; }

    /// <summary>Its entry in the event log (FK, cascade).</summary>
    public long EventId { get; set; }

    /// <summary>Navigation to the log entry.</summary>
    public DeviceEvent? Event { get; set; }

    /// <summary>When it searched (UTC) - the same instant as the event's.</summary>
    public DateTime OccurredAt { get; set; }

    /// <summary>
    /// Whether <see cref="OccurredAt"/> is the tracker's own clock. When it is not, the
    /// message may have waited on the SD card for days, so the search is listed in the
    /// event log but not matched to a trip or to the alert.
    /// </summary>
    public bool TimeKnown { get; set; }

    /// <summary><see cref="Dtos.BluetoothSearchTriggerNames"/>.</summary>
    public string Trigger { get; set; } = string.Empty;

    /// <summary>
    /// Whether any known device answered. Derivable from <see cref="Sightings"/>, kept here
    /// so the device list can read the latest search's outcome from one indexed row.
    /// </summary>
    public bool FoundAny { get; set; }

    /// <summary>The devices that answered.</summary>
    public List<BluetoothSighting> Sightings { get; set; } = [];
}

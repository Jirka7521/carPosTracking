using CarPosAPI.Data.Entities;
using CarPosAPI.Dtos;

namespace CarPosAPI.Services.Bluetooth;

/// <summary>
/// Builds the event-log entries for what people do to the list of known devices. The
/// tracker's own searches are logged by <see cref="Ingest.DeviceStatusWriter"/>.
/// </summary>
internal static class BluetoothEvents
{
    /// <summary>One entry, happening now.</summary>
    /// <param name="deviceRowId">Internal id of the tracker.</param>
    /// <param name="reason">
    /// <see cref="DeviceEventReasonNames.DeviceAdded"/>, <c>DeviceRenamed</c> or <c>DeviceRemoved</c>.
    /// </param>
    /// <param name="actorUserId">Who did it.</param>
    /// <param name="subjectName">The device's name after the change.</param>
    /// <param name="previousName">Its name before a rename; null otherwise.</param>
    /// <param name="utcNow">Current UTC time.</param>
    /// <returns>The entry, not yet attached to a context.</returns>
    public static DeviceEvent Create(
        Guid deviceRowId,
        string reason,
        int actorUserId,
        string subjectName,
        string? previousName,
        DateTime utcNow)
    {
        return new DeviceEvent
        {
            DeviceId = deviceRowId,
            ReceivedAt = utcNow,
            OccurredAt = utcNow,
            Kind = DeviceEventKindNames.Bluetooth,
            Reason = reason,
            Severity = DeviceEventSeverityNames.Normal,
            ActorUserId = actorUserId,
            SubjectName = subjectName,
            PreviousName = previousName,
        };
    }
}

using CarPosAPI.Services.Ingest;

namespace CarPosAPI.Services.Bluetooth;

/// <summary>
/// The server's side of the conversation about Bluetooth with a tracker: reacts to what its
/// status messages say, after <see cref="IDeviceStatusWriter"/> has stored them.
/// </summary>
internal interface IBluetoothTrackerSync
{
    /// <summary>Acts on one validated status message; does nothing for one without Bluetooth content.</summary>
    /// <param name="deviceRowId">Internal id of the tracker.</param>
    /// <param name="status">The validated message.</param>
    /// <param name="cancellationToken">Cancels the work.</param>
    /// <returns>A task that completes when the message has been acted on.</returns>
    Task HandleAsync(Guid deviceRowId, ValidatedDeviceStatus status, CancellationToken cancellationToken);
}

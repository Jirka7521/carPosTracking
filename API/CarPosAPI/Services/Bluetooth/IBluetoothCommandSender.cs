namespace CarPosAPI.Services.Bluetooth;

/// <summary>Signs Bluetooth commands and sends them to a tracker.</summary>
internal interface IBluetoothCommandSender
{
    /// <summary>
    /// Signs and publishes one command. Best effort: whatever has to reach the tracker is
    /// repeated when it next comes online (<see cref="IBluetoothTrackerSync"/>).
    /// </summary>
    /// <param name="deviceRowId">Internal id of the tracker.</param>
    /// <param name="command">See <see cref="Dtos.BluetoothCommandNames"/>.</param>
    /// <param name="session">The pairing session, or null.</param>
    /// <param name="candidate">The candidate's number, or null.</param>
    /// <param name="reference">The known device's id, or null.</param>
    /// <param name="accept">The person's verdict on the code, or null.</param>
    /// <param name="cancellationToken">Cancels the work.</param>
    /// <returns>
    /// False when it could not be sent: no broker, no key, or a tracker that has never
    /// announced itself as able to do Bluetooth.
    /// </returns>
    Task<bool> SendAsync(
        Guid deviceRowId,
        string command,
        Guid? session = null,
        int? candidate = null,
        Guid? reference = null,
        bool? accept = null,
        CancellationToken cancellationToken = default);
}

namespace CarPosAPI.Services.Bluetooth;

/// <summary>Reads how long one Bluetooth search says anything about who is in the car.</summary>
internal interface IBluetoothFreshnessReader
{
    /// <summary>
    /// The time a search stays valid: twice the longest search interval among the settings
    /// the tracker may be running, so that a single missed search changes nothing.
    /// </summary>
    /// <param name="deviceRowId">Internal id of the tracker.</param>
    /// <param name="cancellationToken">Cancels the database work.</param>
    /// <returns>The time; the default interval doubled when no settings exist.</returns>
    Task<TimeSpan> ReadAsync(Guid deviceRowId, CancellationToken cancellationToken);
}

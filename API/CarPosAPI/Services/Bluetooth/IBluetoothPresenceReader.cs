using CarPosAPI.Dtos;

namespace CarPosAPI.Services.Bluetooth;

/// <summary>Reads which known Bluetooth devices were in the car on given trips.</summary>
internal interface IBluetoothPresenceReader
{
    /// <summary>Describes a page of trips in a fixed number of queries.</summary>
    /// <param name="deviceRowId">Internal id of the tracker, already authorised.</param>
    /// <param name="windows">The trips.</param>
    /// <param name="cancellationToken">Cancels the database work.</param>
    /// <returns>By trip id; a trip without an entry has nothing to say about Bluetooth.</returns>
    Task<Dictionary<long, TripBluetoothDto>> ReadAsync(
        Guid deviceRowId,
        IReadOnlyList<PresenceWindow> windows,
        CancellationToken cancellationToken);
}

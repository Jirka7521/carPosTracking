namespace CarPosAPI.Services.Bluetooth;

/// <summary>One search near one trip, as <see cref="BluetoothPresenceReader"/> reads it.</summary>
/// <param name="TripId">The trip.</param>
/// <param name="OccurredAt">When the search ran (UTC).</param>
/// <param name="Trigger">See <see cref="Dtos.BluetoothSearchTriggerNames"/>.</param>
/// <param name="Found">Ids of the known devices that answered.</param>
internal sealed record TripSearchRow(long TripId, DateTime OccurredAt, string Trigger, List<Guid> Found);

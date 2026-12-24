namespace CarPosAPI.Services.Ingest;

/// <summary>A tracker's search for its known Bluetooth devices, validated.</summary>
/// <param name="Trigger">See <see cref="Dtos.BluetoothSearchTriggerNames"/>.</param>
/// <param name="FoundReferences">
/// Ids of the known devices that answered, distinct. Not yet checked against the database:
/// the writer ignores one this server does not know or had already removed.
/// </param>
internal sealed record ValidatedBluetoothSearch(string Trigger, IReadOnlyList<Guid> FoundReferences);

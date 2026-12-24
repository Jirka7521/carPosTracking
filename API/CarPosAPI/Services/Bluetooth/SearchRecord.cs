namespace CarPosAPI.Services.Bluetooth;

/// <summary>One stored search as <see cref="BluetoothPresenceCalculator"/> needs it.</summary>
/// <param name="OccurredAt">When it ran (UTC).</param>
/// <param name="Trigger">See <see cref="Dtos.BluetoothSearchTriggerNames"/>.</param>
/// <param name="Found">Ids of the known devices that answered.</param>
internal sealed record SearchRecord(DateTime OccurredAt, string Trigger, IReadOnlyList<Guid> Found);

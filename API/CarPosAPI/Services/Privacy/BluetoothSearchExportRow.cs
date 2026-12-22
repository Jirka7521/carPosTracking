namespace CarPosAPI.Services.Privacy;

/// <summary>One search for known Bluetooth devices in a data export.</summary>
/// <param name="OccurredAt">When it ran (UTC).</param>
/// <param name="Trigger">What started it.</param>
/// <param name="FoundDeviceIds">Ids of the known devices that answered.</param>
public sealed record BluetoothSearchExportRow(DateTime OccurredAt, string Trigger, List<Guid> FoundDeviceIds);

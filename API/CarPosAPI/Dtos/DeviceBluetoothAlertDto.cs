namespace CarPosAPI.Dtos;

/// <summary>
/// The red alert on a device: the car moved, the tracker searched, and none of its known
/// Bluetooth devices was there. Stands until a later search finds one.
/// </summary>
/// <param name="OccurredAt">When the unsuccessful search ran (UTC).</param>
/// <param name="Trigger">See <see cref="BluetoothSearchTriggerNames"/>.</param>
public sealed record DeviceBluetoothAlertDto(DateTime OccurredAt, string Trigger);

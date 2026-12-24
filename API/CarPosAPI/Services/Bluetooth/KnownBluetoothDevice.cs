namespace CarPosAPI.Services.Bluetooth;

/// <summary>A known device, removed ones included, as a trip describes it.</summary>
/// <param name="Id">Its id.</param>
/// <param name="Name">Its shared name.</param>
/// <param name="Category">See <see cref="Dtos.BluetoothCategoryNames"/>.</param>
/// <param name="Protection">See <see cref="Dtos.BluetoothProtectionNames"/>.</param>
/// <param name="AddedAt">When it was added (UTC).</param>
/// <param name="RemovedAt">When it was removed (UTC), or null.</param>
internal sealed record KnownBluetoothDevice(
    Guid Id,
    string Name,
    string Category,
    string Protection,
    DateTime AddedAt,
    DateTime? RemovedAt);

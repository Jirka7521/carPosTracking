namespace CarPosAPI.Services.Privacy;

/// <summary>One known Bluetooth device in a data export.</summary>
/// <param name="Id">Its id, which the exported searches refer to.</param>
/// <param name="Name">Its shared name.</param>
/// <param name="Category">What it is.</param>
/// <param name="Protection">How hard it is to impersonate.</param>
/// <param name="AddedAt">When it was added (UTC).</param>
/// <param name="AddedByYou">Whether the person exporting added it.</param>
/// <param name="RemovedAt">When it was removed (UTC), or null.</param>
public sealed record BluetoothDeviceExportRow(
    Guid Id,
    string Name,
    string Category,
    string Protection,
    DateTime AddedAt,
    bool AddedByYou,
    DateTime? RemovedAt);

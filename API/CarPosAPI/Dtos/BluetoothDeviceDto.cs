namespace CarPosAPI.Dtos;

/// <summary>One known Bluetooth device, as everybody with access to the tracker sees it.</summary>
/// <param name="Id">Its id - what renaming and removing address.</param>
/// <param name="Name">The shared name.</param>
/// <param name="Category">See <see cref="BluetoothCategoryNames"/>.</param>
/// <param name="Protection">See <see cref="BluetoothProtectionNames"/>.</param>
/// <param name="AddedByName">Who added it, or null once that account has been erased.</param>
/// <param name="AddedAt">When it was added (UTC).</param>
/// <param name="LastSeenAt">When a search last found it (UTC), or null when none has yet.</param>
/// <param name="MissingSince">
/// Since when the tracker no longer has it although nobody removed it (UTC), or null. It has
/// to be removed and paired again.
/// </param>
public sealed record BluetoothDeviceDto(
    Guid Id,
    string Name,
    string Category,
    string Protection,
    string? AddedByName,
    DateTime AddedAt,
    DateTime? LastSeenAt,
    DateTime? MissingSince);

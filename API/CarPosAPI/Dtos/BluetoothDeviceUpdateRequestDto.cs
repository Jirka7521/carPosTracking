using System.ComponentModel.DataAnnotations;

namespace CarPosAPI.Dtos;

/// <summary>Body of <c>PUT /api/devices/{deviceId}/bluetooth/{id}</c>.</summary>
public sealed record BluetoothDeviceUpdateRequestDto
{
    /// <summary>The new shared name.</summary>
    [Required]
    [StringLength(BluetoothRules.MaxNameLength, MinimumLength = 1)]
    public string Name { get; init; } = string.Empty;

    /// <summary>What it is - see <see cref="BluetoothCategoryNames"/>.</summary>
    [Required]
    [AllowedValues(
        BluetoothCategoryNames.Phone,
        BluetoothCategoryNames.Watch,
        BluetoothCategoryNames.Audio,
        BluetoothCategoryNames.Tag,
        BluetoothCategoryNames.Computer,
        BluetoothCategoryNames.Other)]
    public string Category { get; init; } = string.Empty;
}

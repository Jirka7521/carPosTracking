using System.ComponentModel.DataAnnotations;

namespace CarPosAPI.Dtos;

/// <summary>Body of <c>POST /api/devices/{deviceId}/bluetooth/pairing/select</c>.</summary>
public sealed record BluetoothPairingSelectRequestDto
{
    /// <summary>The candidate's number.</summary>
    [Range(0, int.MaxValue)]
    public int Candidate { get; init; }

    /// <summary>The name everybody with access will see.</summary>
    [Required]
    [StringLength(BluetoothRules.MaxNameLength, MinimumLength = 1)]
    public string Name { get; init; } = string.Empty;

    /// <summary>
    /// What it is - see <see cref="BluetoothCategoryNames"/>. Null keeps what the device
    /// says about itself.
    /// </summary>
    [AllowedValues(
        null,
        BluetoothCategoryNames.Phone,
        BluetoothCategoryNames.Watch,
        BluetoothCategoryNames.Audio,
        BluetoothCategoryNames.Tag,
        BluetoothCategoryNames.Computer,
        BluetoothCategoryNames.Other)]
    public string? Category { get; init; }
}

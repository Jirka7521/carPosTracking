using System.ComponentModel.DataAnnotations;

namespace CarPosAPI.Dtos;

/// <summary>Body of <c>POST /api/devices/{deviceId}/bluetooth/pairing/confirm</c>.</summary>
public sealed record BluetoothPairingConfirmRequestDto
{
    /// <summary>
    /// Whether the code on the device is the same as on the dashboard. Nullable and
    /// required, so a body that forgot it is refused instead of read as "no".
    /// </summary>
    [Required]
    public bool? CodesMatch { get; init; }
}

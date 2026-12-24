using System.ComponentModel.DataAnnotations;

namespace CarPosAPI.Dtos;

/// <summary>
/// Request to mint a share link. Validated here for shape; the window's length and
/// the per-device link ceiling are business rules and live in
/// <see cref="Services.Sharing.ShareLinkService"/>.
/// </summary>
/// <param name="DeviceId">MQTT identity of the device to share. The caller must hold <c>CanShare</c> on it.</param>
/// <param name="Label">
/// Optional. What the visitor will see the tracker called. Left empty, the
/// device's display name is used. It is worth setting: it is the visitor's only
/// name for the thing, so it can be "the car" rather than anything identifying.
/// </param>
/// <param name="ValidFrom">Start of the window (UTC).</param>
/// <param name="ValidUntil">End of the window (UTC).</param>
/// <param name="Scope">One of <see cref="ShareScopeNames"/>. Unrecognised values are refused rather than defaulted.</param>
/// <param name="IncludeSpeed">Whether speed travels with each fix.</param>
/// <param name="IncludeBattery">Whether the battery percentage travels with each fix.</param>
/// <param name="BluetoothDeviceIds">
/// Show a fix only while at least one of these known devices was in the car. Null for no
/// such condition; an empty list is refused, so that it can never mean "show everything".
/// </param>
/// <param name="Zone">
/// Show a fix only inside this polygon: its corners in order, the first one not repeated.
/// Null for no such condition. With both conditions set, both must hold.
/// </param>
public sealed record ShareLinkCreateRequestDto(
    [Required]
    [StringLength(64, MinimumLength = 1)]
    string DeviceId,

    [StringLength(80)]
    string? Label,

    [Required]
    DateTime ValidFrom,

    [Required]
    DateTime ValidUntil,

    [Required]
    [StringLength(32, MinimumLength = 1)]
    string Scope,

    bool IncludeSpeed,

    bool IncludeBattery,

    IReadOnlyList<Guid>? BluetoothDeviceIds,

    IReadOnlyList<ShareZonePointDto>? Zone);

using System.ComponentModel.DataAnnotations;

namespace CarPosAPI.Dtos;

/// <summary>
/// One corner of a share link's zone. Creator-side only: a visitor is never told that a
/// zone exists, let alone where it is.
/// </summary>
/// <param name="Latitude">Decimal degrees, +N/−S.</param>
/// <param name="Longitude">Decimal degrees, +E/−W.</param>
public sealed record ShareZonePointDto(
    [Range(-90.0, 90.0)]
    double Latitude,
    [Range(-180.0, 180.0)]
    double Longitude);

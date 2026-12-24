using CarPosAPI.Data.Entities;
using CarPosAPI.Dtos;
using NpgsqlTypes;

namespace CarPosAPI.Services.Sharing;

/// <summary>
/// The columns of a <see cref="ShareLink"/> that are safe to read.
///
/// <para>
/// It exists so the management query can project in SQL and still have a named
/// type to hand around -- CLAUDE.md's rule against anonymous types, and the reason
/// behind it. No secret is among its columns — only digests are stored, and they
/// stay in the database; the device row id and the internal Guid stop here too.
/// </para>
/// </summary>
/// <param name="Id">The link's id.</param>
/// <param name="Label">What the visitor sees the tracker called.</param>
/// <param name="ValidFrom">Start of the window (UTC).</param>
/// <param name="ValidUntil">End of the window (UTC).</param>
/// <param name="Scope">How much history the link exposes.</param>
/// <param name="IncludeSpeed">Whether speed travels with each fix.</param>
/// <param name="IncludeBattery">Whether the battery percentage travels with each fix.</param>
/// <param name="CreatedAt">When the link was minted (UTC).</param>
/// <param name="RevokedAt">When it was withdrawn (UTC), or null.</param>
/// <param name="SuccessfulRedeems">How many times the code was entered correctly.</param>
/// <param name="LastAccessedAt">When it was last opened successfully (UTC), or null.</param>
/// <param name="FailedAttempts">Consecutive wrong-code attempts since the last success.</param>
/// <param name="LockedUntil">End of any cooldown (UTC), or null.</param>
/// <param name="RequireBluetooth">Whether the Bluetooth condition is on.</param>
/// <param name="BluetoothDevices">The devices of that condition.</param>
/// <param name="Zone">The area a fix must lie in, or null.</param>
internal sealed record ShareLinkRow(
    Guid Id,
    string Label,
    DateTime ValidFrom,
    DateTime ValidUntil,
    ShareScope Scope,
    bool IncludeSpeed,
    bool IncludeBattery,
    DateTime CreatedAt,
    DateTime? RevokedAt,
    int SuccessfulRedeems,
    DateTime? LastAccessedAt,
    int FailedAttempts,
    DateTime? LockedUntil,
    bool RequireBluetooth,
    IReadOnlyList<ShareLinkBluetoothDeviceDto> BluetoothDevices,
    NpgsqlPolygon? Zone)
{
    /// <summary>
    /// Builds a row from an entity already in memory, for the create path — which
    /// has just written the link and would otherwise re-read it only to project.
    /// </summary>
    /// <param name="link">The freshly saved link, its Bluetooth devices loaded.</param>
    /// <returns>The same values in the projected shape.</returns>
    public static ShareLinkRow From(ShareLink link)
    {
        ArgumentNullException.ThrowIfNull(link);

        return new ShareLinkRow(
            link.Id,
            link.Label,
            link.ValidFrom,
            link.ValidUntil,
            link.Scope,
            link.IncludeSpeed,
            link.IncludeBattery,
            link.CreatedAt,
            link.RevokedAt,
            link.SuccessfulRedeems,
            link.LastAccessedAt,
            link.FailedAttempts,
            link.LockedUntil,
            link.RequireBluetooth,
            link.BluetoothDevices
                .OrderBy(choice => choice.BluetoothDevice!.Name, StringComparer.CurrentCultureIgnoreCase)
                .Select(choice => new ShareLinkBluetoothDeviceDto(
                    choice.BluetoothDeviceId,
                    choice.BluetoothDevice!.Name,
                    choice.BluetoothDevice.RemovedAt != null))
                .ToList(),
            link.Zone);
    }
}

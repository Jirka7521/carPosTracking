using NpgsqlTypes;

namespace CarPosAPI.Data;

/// <summary>
/// SQL functions behind a share link's zone, callable from LINQ. Registered in
/// <see cref="CarPosDbContext"/> and created by the <c>AddShareLinkConditions</c>
/// migration.
/// </summary>
public static class ShareZoneFunctions
{
    /// <summary>
    /// Whether a zone contains a point, its border included. Runs in the database only, so
    /// that a hidden fix never takes up a place under the share view's row cap.
    /// </summary>
    /// <param name="zone">The zone; each point is (longitude, latitude).</param>
    /// <param name="latitude">Decimal degrees, +N/−S.</param>
    /// <param name="longitude">Decimal degrees, +E/−W.</param>
    /// <returns>Never returns in .NET; the translated call yields the answer.</returns>
    /// <exception cref="NotSupportedException">Always, when called outside a query.</exception>
    public static bool Covers(NpgsqlPolygon zone, double latitude, double longitude)
    {
        throw new NotSupportedException("share_zone_covers runs in the database only.");
    }
}

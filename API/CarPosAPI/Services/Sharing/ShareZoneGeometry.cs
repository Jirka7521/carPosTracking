using CarPosAPI.Dtos;
using NpgsqlTypes;

namespace CarPosAPI.Services.Sharing;

/// <summary>
/// Turns the corners drawn on the map into the stored zone and back, refusing shapes
/// whose inside is ambiguous. Coordinates are treated as a flat plane, the way the map
/// draws the straight edges the creator sees.
///
/// Static and database-free, so <c>ShareZoneGeometryTests</c> can hold every rule to
/// account.
/// </summary>
internal static class ShareZoneGeometry
{
    /// <summary>
    /// Smallest accepted area in square degrees - around a square metre. Below it the
    /// corners lie on one line and the zone could never contain a fix.
    /// </summary>
    private const double MinArea = 1e-10;

    /// <summary>
    /// Longest accepted span in degrees of longitude. A wider shape would really mean the
    /// other way around the globe, which a flat plane cannot express.
    /// </summary>
    private const double MaxLongitudeSpan = 180.0;

    /// <summary>Checks the corners and builds the zone.</summary>
    /// <param name="points">The corners in drawing order, the first one not repeated.</param>
    /// <param name="zone">The zone, when valid.</param>
    /// <returns>True when the corners form one simple polygon.</returns>
    public static bool TryBuild(IReadOnlyList<ShareZonePointDto> points, out NpgsqlPolygon zone)
    {
        ArgumentNullException.ThrowIfNull(points);

        zone = default;

        if (points.Count is < ShareLinkRules.MinZonePoints or > ShareLinkRules.MaxZonePoints
            || points.Max(point => point.Longitude) - points.Min(point => point.Longitude) >= MaxLongitudeSpan
            || Area(points) < MinArea
            || HasTouchingEdges(points))
        {
            return false;
        }

        zone = new NpgsqlPolygon(points.Select(point => new NpgsqlPoint(point.Longitude, point.Latitude)));
        return true;
    }

    /// <summary>Reads the corners back out of a stored zone.</summary>
    /// <param name="zone">The stored zone, or null.</param>
    /// <returns>The corners in drawing order, or null when the link has no zone.</returns>
    public static IReadOnlyList<ShareZonePointDto>? ToPoints(NpgsqlPolygon? zone)
    {
        return zone?.Select(point => new ShareZonePointDto(point.Y, point.X)).ToList();
    }

    /// <summary>The enclosed area, by the shoelace formula.</summary>
    /// <param name="points">The corners.</param>
    /// <returns>The area in square degrees.</returns>
    private static double Area(IReadOnlyList<ShareZonePointDto> points)
    {
        // Measured from the first corner: subtracting large, nearly equal products would
        // drown a small zone in rounding.
        ShareZonePointDto origin = points[0];
        double doubled = 0.0;

        for (int index = 1; index < points.Count - 1; index++)
        {
            doubled += Turn(origin, points[index], points[index + 1]);
        }

        return Math.Abs(doubled) / 2.0;
    }

    /// <summary>
    /// Whether any two edges meet anywhere but at the corner that neighbours share. That
    /// covers crossings, repeated corners and a corner lying on another edge.
    /// </summary>
    /// <param name="points">The corners.</param>
    /// <returns>True when the outline touches itself.</returns>
    private static bool HasTouchingEdges(IReadOnlyList<ShareZonePointDto> points)
    {
        int count = points.Count;

        for (int first = 0; first < count; first++)
        {
            ShareZonePointDto start = points[first];
            ShareZonePointDto end = points[(first + 1) % count];
            ShareZonePointDto next = points[(first + 2) % count];

            // Neighbours always share a corner, so only folding straight back on oneself
            // is wrong. A corner in the middle of a straight side is fine.
            if (start == end || (Turn(start, end, next) == 0.0 && !IsBetween(start, end, next)))
            {
                return true;
            }

            for (int second = first + 2; second < count; second++)
            {
                if (first == 0 && second == count - 1)
                {
                    continue; // The closing edge is a neighbour of the first one.
                }

                if (Touch(start, end, points[second], points[(second + 1) % count]))
                {
                    return true;
                }
            }
        }

        return false;
    }

    /// <summary>Whether two edges have a point in common.</summary>
    /// <param name="a">Start of the first edge.</param>
    /// <param name="b">End of the first edge.</param>
    /// <param name="c">Start of the second edge.</param>
    /// <param name="d">End of the second edge.</param>
    /// <returns>True when they cross or touch.</returns>
    private static bool Touch(ShareZonePointDto a, ShareZonePointDto b, ShareZonePointDto c, ShareZonePointDto d)
    {
        int cSide = Math.Sign(Turn(a, b, c));
        int dSide = Math.Sign(Turn(a, b, d));
        int aSide = Math.Sign(Turn(c, d, a));
        int bSide = Math.Sign(Turn(c, d, b));

        if (cSide != dSide && aSide != bSide)
        {
            return true;
        }

        return (cSide == 0 && IsBetween(a, c, b))
            || (dSide == 0 && IsBetween(a, d, b))
            || (aSide == 0 && IsBetween(c, a, d))
            || (bSide == 0 && IsBetween(c, b, d));
    }

    /// <summary>Which way the path a-b-c turns.</summary>
    /// <param name="a">First point.</param>
    /// <param name="b">Second point.</param>
    /// <param name="c">Third point.</param>
    /// <returns>Positive for left, negative for right, zero for straight on.</returns>
    private static double Turn(ShareZonePointDto a, ShareZonePointDto b, ShareZonePointDto c)
    {
        return ((b.Longitude - a.Longitude) * (c.Latitude - a.Latitude))
            - ((b.Latitude - a.Latitude) * (c.Longitude - a.Longitude));
    }

    /// <summary>Whether a point already known to be on the line lies between two others.</summary>
    /// <param name="from">One end.</param>
    /// <param name="point">The point.</param>
    /// <param name="to">The other end.</param>
    /// <returns>True when it does, ends included.</returns>
    private static bool IsBetween(ShareZonePointDto from, ShareZonePointDto point, ShareZonePointDto to)
    {
        return point.Longitude >= Math.Min(from.Longitude, to.Longitude)
            && point.Longitude <= Math.Max(from.Longitude, to.Longitude)
            && point.Latitude >= Math.Min(from.Latitude, to.Latitude)
            && point.Latitude <= Math.Max(from.Latitude, to.Latitude);
    }
}

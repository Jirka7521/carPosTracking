namespace CarPosAPI.Dtos;

/// <summary>Limits of a share link's optional conditions. The dashboard mirrors them.</summary>
public static class ShareLinkRules
{
    /// <summary>Fewest corners that enclose anything.</summary>
    public const int MinZonePoints = 3;

    /// <summary>
    /// Most corners a zone may have. Plenty for a shape drawn by hand, and it bounds both
    /// the quadratic crossing check and the per-fix test in the database.
    /// </summary>
    public const int MaxZonePoints = 50;
}

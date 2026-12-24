using CarPosAPI.Dtos;
using CarPosAPI.Services.Sharing;
using NpgsqlTypes;

namespace CarPosAPI.Tests;

/// <summary>
/// Which shapes <see cref="ShareZoneGeometry"/> accepts as a share link's zone. A shape
/// that crosses itself has no clear inside, so letting one through would mean sharing
/// positions the creator believes are hidden.
/// </summary>
public sealed class ShareZoneGeometryTests
{
    /// <summary>Builds corners from (longitude, latitude) pairs.</summary>
    private static List<ShareZonePointDto> Corners(params (double Longitude, double Latitude)[] corners)
    {
        return corners.Select(corner => new ShareZonePointDto(corner.Latitude, corner.Longitude)).ToList();
    }

    /// <summary>A regular polygon near Prague.</summary>
    private static List<ShareZonePointDto> Regular(int count)
    {
        return Enumerable.Range(0, count)
            .Select(index => 2 * Math.PI * index / count)
            .Select(angle => new ShareZonePointDto(50 + (0.01 * Math.Sin(angle)), 14 + (0.01 * Math.Cos(angle))))
            .ToList();
    }

    [Theory]
    [InlineData(ShareLinkRules.MinZonePoints)]
    [InlineData(6)]
    [InlineData(ShareLinkRules.MaxZonePoints)]
    public void ASimpleShapeSurvivesTheRoundTrip(int count)
    {
        List<ShareZonePointDto> corners = Regular(count);

        Assert.True(ShareZoneGeometry.TryBuild(corners, out NpgsqlPolygon zone));
        Assert.Equal(corners, ShareZoneGeometry.ToPoints(zone));

        corners.Reverse();
        Assert.True(ShareZoneGeometry.TryBuild(corners, out _));
    }

    [Theory]
    [InlineData(0)]
    [InlineData(2)]
    [InlineData(ShareLinkRules.MaxZonePoints + 1)]
    public void TooFewOrTooManyCornersAreRefused(int count)
    {
        Assert.False(ShareZoneGeometry.TryBuild(Regular(count), out _));
    }

    [Fact]
    public void AConcaveShapeAndACornerOnAStraightSideAreFine()
    {
        Assert.True(ShareZoneGeometry.TryBuild(Corners((0, 0), (4, 0), (4, 4), (2, 1), (0, 4)), out _));
        Assert.True(ShareZoneGeometry.TryBuild(Corners((0, 0), (2, 0), (4, 0), (4, 4)), out _));
    }

    [Fact]
    public void AnOutlineThatTouchesItselfIsRefused()
    {
        // A bow tie, a repeated corner, a corner resting on another side, and a spike.
        Assert.False(ShareZoneGeometry.TryBuild(Corners((0, 0), (4, 3), (4, 0), (0, 4)), out _));
        Assert.False(ShareZoneGeometry.TryBuild(Corners((0, 0), (0, 0), (4, 0), (4, 4)), out _));
        Assert.False(ShareZoneGeometry.TryBuild(Corners((0, 0), (4, 0), (4, 4), (2, 0), (0, 4)), out _));
        Assert.False(ShareZoneGeometry.TryBuild(Corners((0, 0), (4, 0), (2, 0), (2, 4)), out _));
    }

    [Fact]
    public void AShapeWithoutAreaOrAroundTheGlobeIsRefused()
    {
        Assert.False(ShareZoneGeometry.TryBuild(Corners((0, 0), (1, 1), (2, 2)), out _));
        Assert.False(ShareZoneGeometry.TryBuild(Corners((-179, 0), (179, 0), (179, 1)), out _));
    }

    [Fact]
    public void ALinkWithoutAZoneHasNoCorners()
    {
        Assert.Null(ShareZoneGeometry.ToPoints(null));
    }
}

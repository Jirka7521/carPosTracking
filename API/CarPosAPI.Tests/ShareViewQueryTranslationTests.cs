using CarPosAPI.Data;
using CarPosAPI.Data.Entities;
using CarPosAPI.Dtos;
using CarPosAPI.Services.Bluetooth;
using CarPosAPI.Services.Sharing;
using Microsoft.EntityFrameworkCore;
using NpgsqlTypes;

namespace CarPosAPI.Tests;

/// <summary>
/// Proves the visitor's position query actually becomes SQL.
///
/// <para>
/// <see cref="Services.Sharing.ShareViewService"/> decides the two optional
/// fields inside the projection — <c>includeSpeed ? position.SpeedKmph : null</c>
/// — so that a value the share does not cover has no path to a response. That is
/// the right shape for the guarantee and a translation risk for EF: a conditional
/// producing a nullable from a non-nullable column is the kind of expression that
/// gets evaluated client-side, or refused outright, depending on the provider.
/// </para>
///
/// <para>
/// Either failure is invisible until a real visitor opens a real share, which is
/// the worst moment to find out. <c>ToQueryString()</c> compiles the query through
/// the actual Npgsql provider without opening a connection, so the check costs
/// nothing and needs no database.
/// </para>
/// </summary>
public sealed class ShareViewQueryTranslationTests
{
    /// <summary>
    /// Never connected to. The provider needs a well-formed string to build its
    /// SQL; <c>ToQueryString</c> stops short of executing anything.
    /// </summary>
    private const string UnusedConnectionString =
        "Host=localhost;Database=carpos_translation_check;Username=none;Password=none";

    private static CarPosDbContext CreateContext()
    {
        DbContextOptions<CarPosDbContext> options = new DbContextOptionsBuilder<CarPosDbContext>()
            .UseNpgsql(UnusedConnectionString)
            .Options;

        return new CarPosDbContext(options);
    }

    // All four combinations rather than a representative few. The two rows where
    // speed and battery disagree are the only thing in this build that would notice
    // the two being wired to each other's flag — a mistake that compiles, translates
    // to valid SQL, and hands a visitor a field the creator switched off.
    [Theory]
    [InlineData(false, false)]
    [InlineData(true, false)]
    [InlineData(false, true)]
    [InlineData(true, true)]
    public void TheSharedProjectionTranslatesToSql(
        bool includeSpeed,
        bool includeBattery)
    {
        using CarPosDbContext context = CreateContext();

        DateTime from = new DateTime(2026, 9, 12, 10, 0, 0, DateTimeKind.Utc);
        DateTime to = new DateTime(2026, 9, 12, 18, 0, 0, DateTimeKind.Utc);

        ShareLinkViewRow link = Link(from, to) with { IncludeSpeed = includeSpeed, IncludeBattery = includeBattery };

        IQueryable<SharedPositionDto> query =
            ShareViewService.BuildPositionQuery(context, link, from, to, TimeSpan.Zero);

        string sql = query.ToQueryString();

        // Bounded in SQL, not in memory: an unbounded read of this table is how the
        // API falls over, and a client-evaluated LIMIT is no limit at all.
        Assert.Contains("LIMIT", sql, StringComparison.OrdinalIgnoreCase);
        Assert.Contains("ORDER BY", sql, StringComparison.OrdinalIgnoreCase);

        // The columns the share does not cover must not be selected at all.
        AssertColumnPresence(sql, "speed_kmph", includeSpeed);
        AssertColumnPresence(sql, "battery_pct", includeBattery);

        // And the ones it never covers, whatever the flags say.
        Assert.DoesNotContain("altitude_m", sql, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("accel_x_g", sql, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("received_at", sql, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public void TheShareLookupProjectionTranslatesToSql()
    {
        using CarPosDbContext context = CreateContext();

        Guid shareId = Guid.NewGuid();

        IQueryable<ShareLinkViewRow> query = ShareViewService.BuildLinkQuery(context, shareId);

        string sql = query.ToQueryString();

        // The three credential columns must not be read on a path that runs on every
        // refresh of a public page. They hold the link and code in the clear now, so
        // a visitor-facing query touching them matters more than it used to, not less.
        Assert.DoesNotContain("verifier", sql, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("passphrase", sql, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("selector", sql, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public void ALinkWithoutConditionsAsksForNothingMore()
    {
        string sql = ConditionSql(link => link);

        Assert.DoesNotContain("share_zone_covers", sql, StringComparison.Ordinal);
        Assert.DoesNotContain("bluetooth_searches", sql, StringComparison.Ordinal);
    }

    [Fact]
    public void BothConditionsAreJudgedInSqlBeforeTheRowCap()
    {
        string sql = ConditionSql(link => link with
        {
            Scope = ShareScope.FullTrack,
            Zone = Triangle,
            RequireBluetooth = true,
            BluetoothDeviceIds = [Guid.NewGuid()],
        });

        // After the cap, hidden fixes would use up the visible ones' places.
        int cap = sql.LastIndexOf("LIMIT", StringComparison.Ordinal);

        Assert.InRange(sql.IndexOf("share_zone_covers", StringComparison.Ordinal), 0, cap);
        Assert.InRange(sql.IndexOf("bluetooth_searches", StringComparison.Ordinal), 0, cap);
        Assert.Contains("time_known", sql, StringComparison.Ordinal);
    }

    [Fact]
    public void ALatestOnlyShareKeepsTheLastFixThatMetTheConditions()
    {
        string sql = ConditionSql(link => link with { Zone = Triangle });

        // The zone judges first, the newest of what is left is picked last. Reversed, the
        // pin would disappear the moment the car leaves the zone.
        int judge = sql.IndexOf("share_zone_covers", StringComparison.Ordinal);
        int pick = sql.IndexOf("LIMIT", StringComparison.Ordinal);

        Assert.InRange(judge, 0, pick);
    }

    [Fact]
    public void ABluetoothConditionThatLostItsDevicesStillFilters()
    {
        string sql = ConditionSql(link => link with { RequireBluetooth = true });

        Assert.Contains("bluetooth_searches", sql, StringComparison.Ordinal);
    }

    [Fact]
    public void TheSearchIntervalIsReadInSql()
    {
        using CarPosDbContext context = CreateContext();

        string revisions = BluetoothFreshnessReader.BuildRevisionQuery(context, Guid.NewGuid()).ToQueryString();
        string profiles = BluetoothFreshnessReader.BuildProfileQuery(context, Guid.NewGuid()).ToQueryString();

        Assert.Contains("bluetooth_interval_s", revisions, StringComparison.Ordinal);
        Assert.Contains("bluetooth_interval_s", profiles, StringComparison.Ordinal);
    }

    private static NpgsqlPolygon Triangle => new NpgsqlPolygon(
        new NpgsqlPoint(14.0, 50.0), new NpgsqlPoint(14.1, 50.0), new NpgsqlPoint(14.0, 50.1));

    /// <summary>A link with nothing optional switched on.</summary>
    /// <param name="from">Start of its window.</param>
    /// <param name="to">End of its window.</param>
    /// <returns>The link.</returns>
    private static ShareLinkViewRow Link(DateTime from, DateTime to)
    {
        return new ShareLinkViewRow(
            Guid.NewGuid(), "The car", from, to, ShareScope.LatestOnly, false, false, null, false, [], null);
    }

    /// <summary>Renders the position query of a link.</summary>
    /// <param name="change">What the link should have besides the defaults.</param>
    /// <returns>The SQL.</returns>
    private static string ConditionSql(Func<ShareLinkViewRow, ShareLinkViewRow> change)
    {
        using CarPosDbContext context = CreateContext();

        DateTime from = new DateTime(2026, 9, 12, 10, 0, 0, DateTimeKind.Utc);
        DateTime to = new DateTime(2026, 9, 12, 18, 0, 0, DateTimeKind.Utc);

        return ShareViewService
            .BuildPositionQuery(context, change(Link(from, to)), from, to, TimeSpan.FromMinutes(20))
            .ToQueryString();
    }

    /// <summary>Asserts a column is read exactly when the share covers it.</summary>
    /// <param name="sql">The compiled query.</param>
    /// <param name="column">The snake_case column name.</param>
    /// <param name="expected">Whether the share includes that field.</param>
    private static void AssertColumnPresence(string sql, string column, bool expected)
    {
        bool present = sql.Contains(column, StringComparison.OrdinalIgnoreCase);

        Assert.True(
            present == expected,
            expected
                ? $"{column} should be selected when the share includes it, but the SQL does not mention it."
                : $"{column} must not be selected when the share excludes it, but the SQL reads it.");
    }
}

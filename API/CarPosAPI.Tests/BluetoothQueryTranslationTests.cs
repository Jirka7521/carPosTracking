using CarPosAPI.Data;
using CarPosAPI.Services.Bluetooth;
using Microsoft.EntityFrameworkCore;

namespace CarPosAPI.Tests;

/// <summary>
/// Proves the Bluetooth reads run in the database. Searches pile up at several per trip, so
/// a join EF evaluated in memory would drag the whole history home for one page of trips.
/// </summary>
public sealed class BluetoothQueryTranslationTests
{
    /// <summary>Never connected to - the provider only needs it to be well-formed.</summary>
    private const string UnusedConnectionString =
        "Host=localhost;Database=carpos_translation_check;Username=none;Password=none";

    private static CarPosDbContext CreateContext()
    {
        return new CarPosDbContext(
            new DbContextOptionsBuilder<CarPosDbContext>().UseNpgsql(UnusedConnectionString).Options);
    }

    [Fact]
    public void TheSearchesOfAPageOfTripsAreMatchedInSql()
    {
        using CarPosDbContext context = CreateContext();

        string sql = BluetoothPresenceReader
            .BuildSearchQuery(context, Guid.NewGuid(), [1, 2], TimeSpan.FromHours(1))
            .ToQueryString();

        Assert.Contains("bluetooth_searches", sql, StringComparison.Ordinal);
        Assert.Contains("occurred_at >=", sql, StringComparison.Ordinal);
        Assert.Contains("occurred_at <=", sql, StringComparison.Ordinal);
        Assert.Contains("time_known", sql, StringComparison.Ordinal);
    }

    [Fact]
    public void TheKnownDeviceListIsOneQueryAndLeavesRemovedOnesOut()
    {
        using CarPosDbContext context = CreateContext();

        string sql = BluetoothDeviceService.BuildListQuery(context, Guid.NewGuid()).ToQueryString();

        Assert.Contains("removed_at IS NULL", sql, StringComparison.Ordinal);
        Assert.Contains("max(", sql, StringComparison.OrdinalIgnoreCase);
        Assert.Contains("ORDER BY", sql, StringComparison.Ordinal);
    }
}

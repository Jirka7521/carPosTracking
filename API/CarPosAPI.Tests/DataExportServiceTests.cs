using System.Data;
using System.Text.Json;
using CarPosAPI.Data;
using CarPosAPI.Options;
using CarPosAPI.Services.Privacy;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging.Abstractions;

namespace CarPosAPI.Tests;

/// <summary>
/// Runs the whole data export, every query of it, without a database.
///
/// <para>
/// The export once failed for every account because three of its queries sorted on a
/// property of the finished export record, which EF Core cannot translate. That throws
/// only when the query runs, so the build was clean and <see cref="DataExportShapeTests"/>,
/// which looks at the records alone, stayed green. This test goes through the public
/// entry point, so a query added later is covered without being listed here.
/// </para>
/// </summary>
public sealed class DataExportServiceTests
{
    /// <summary>Never connected to — the provider only needs it to be well-formed.</summary>
    private const string UnusedConnectionString =
        "Host=localhost;Database=carpos_translation_check;Username=none;Password=none";

    /// <summary>A column only the export's device query selects, which is how it is recognised.</summary>
    private const string DeviceQueryMarker = "tracking_declaration_accepted_at";

    private const string DeviceId = "GNSS01";

    [Fact]
    public async Task EveryQueryOfTheExportRunsAndTheDocumentIsComplete()
    {
        // One device, because the queries for positions, events, trips and Bluetooth run
        // once per device and would otherwise never be reached.
        OfflineDatabaseInterceptor database = new OfflineDatabaseInterceptor(
            sql => sql.Contains(DeviceQueryMarker, StringComparison.Ordinal) ? OneDevice() : new DataTable());

        DbContextOptions<CarPosDbContext> options = new DbContextOptionsBuilder<CarPosDbContext>()
            .UseNpgsql(UnusedConnectionString)
            .AddInterceptors(database)
            .Options;

        using CarPosDbContext context = new CarPosDbContext(options);
        using MemoryStream destination = new MemoryStream();

        DataExportService service = new DataExportService(
            context,
            Microsoft.Extensions.Options.Options.Create(new PrivacyOptions()),
            NullLogger<DataExportService>.Instance);

        await service.WriteExportAsync(userId: 1, destination, CancellationToken.None);

        using JsonDocument document = JsonDocument.Parse(destination.ToArray());

        AssertHasArrays(
            document.RootElement,
            "deviceNicknames",
            "accessGrantsHeld",
            "accessGrantsIssuedToOthers",
            "shareLinksCreated",
            "invitationsMade",
            "configurationProfilesAuthored",
            "configurationRevisionsAuthored");

        JsonElement device = Assert.Single(document.RootElement.GetProperty("devices").EnumerateArray().ToList());

        Assert.Equal(DeviceId, device.GetProperty("deviceId").GetString());
        AssertHasArrays(
            device,
            "positions",
            "statusEvents",
            "journeys",
            "locationRules",
            "trips",
            "knownBluetoothDevices",
            "bluetoothSearches");

        Assert.Contains(
            database.ExecutedSql,
            sql => sql.Contains("device_config_schedule_rules", StringComparison.Ordinal));
    }

    /// <summary>Fails unless every named property is present and is an array.</summary>
    /// <param name="parent">The object to look in.</param>
    /// <param name="propertyNames">The arrays it must carry.</param>
    private static void AssertHasArrays(JsonElement parent, params string[] propertyNames)
    {
        foreach (string propertyName in propertyNames)
        {
            Assert.Equal(JsonValueKind.Array, parent.GetProperty(propertyName).ValueKind);
        }
    }

    /// <summary>One row shaped like <see cref="DeviceExportRow"/>, in constructor order.</summary>
    /// <returns>The table the device query is answered with.</returns>
    private static DataTable OneDevice()
    {
        DataTable table = new DataTable();
        table.Columns.Add(nameof(DeviceExportRow.RowId), typeof(Guid));
        table.Columns.Add(nameof(DeviceExportRow.DeviceId), typeof(string));
        table.Columns.Add(nameof(DeviceExportRow.DisplayName), typeof(string));
        table.Columns.Add(nameof(DeviceExportRow.IsActive), typeof(bool));
        table.Columns.Add(nameof(DeviceExportRow.CreatedAt), typeof(DateTime));
        table.Columns.Add(nameof(DeviceExportRow.LastSeenAt), typeof(DateTime));
        table.Columns.Add(nameof(DeviceExportRow.LastOnlineAt), typeof(DateTime));
        table.Columns.Add(nameof(DeviceExportRow.TrackingDeclarationAcceptedAt), typeof(DateTime));

        table.Rows.Add(
            Guid.NewGuid(),
            DeviceId,
            DBNull.Value,
            true,
            new DateTime(2026, 7, 1, 0, 0, 0, DateTimeKind.Utc),
            DBNull.Value,
            DBNull.Value,
            DBNull.Value);

        return table;
    }
}

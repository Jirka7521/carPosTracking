using CarPosAPI.Data.Entities;
using Microsoft.EntityFrameworkCore;

namespace CarPosAPI.Data;

/// <summary>
/// The application's EF Core context — owner of the carpos schema via migrations.
/// Runtime connections use the least-privilege <c>BE</c> role (DML only);
/// migrations are applied manually as <c>admin</c> (see README). Registered
/// through <c>AddDbContextFactory</c> so singleton ingest services create
/// short-lived contexts safely while future controllers can still inject the
/// scoped context the factory registration also provides.
/// </summary>
public sealed class CarPosDbContext : DbContext
{
    /// <summary>Creates the context with externally configured options.</summary>
    /// <param name="options">Options (provider, connection string) from DI.</param>
    public CarPosDbContext(DbContextOptions<CarPosDbContext> options)
        : base(options)
    {
    }

    /// <summary>Registered tracker devices (including their protected key material).</summary>
    public DbSet<Device> Devices => Set<Device>();

    /// <summary>Decrypted, validated GNSS fixes.</summary>
    public DbSet<Position> Positions => Set<Position>();

    /// <summary>Each device's history: offline and why, notable restarts, wakes and motion steps.</summary>
    public DbSet<DeviceEvent> DeviceEvents => Set<DeviceEvent>();

    /// <summary>The Bluetooth devices each tracker recognises.</summary>
    public DbSet<BluetoothDevice> BluetoothDevices => Set<BluetoothDevice>();

    /// <summary>Every search a tracker made for its known Bluetooth devices.</summary>
    public DbSet<BluetoothSearch> BluetoothSearches => Set<BluetoothSearch>();

    /// <summary>Which known devices answered which search.</summary>
    public DbSet<BluetoothSighting> BluetoothSightings => Set<BluetoothSighting>();

    /// <summary>Dashboard accounts.</summary>
    public DbSet<User> Users => Set<User>();

    /// <summary>Per-(user, device) capability grants — the entire authorisation model.</summary>
    public DbSet<Access> Accesses => Set<Access>();

    /// <summary>Per-user private nicknames for devices.</summary>
    public DbSet<DeviceAlias> DeviceAliases => Set<DeviceAlias>();

    /// <summary>Session tokens ended by sign-out before they expired; pruned once they would have.</summary>
    public DbSet<RevokedSession> RevokedSessions => Set<RevokedSession>();

    /// <summary>Single-use invite codes that open registration; digests only, no personal data.</summary>
    public DbSet<RegistrationInvite> RegistrationInvites => Set<RegistrationInvite>();

    /// <summary>Temporary, account-less links onto a device's positions.</summary>
    public DbSet<ShareLink> ShareLinks => Set<ShareLink>();

    /// <summary>The Bluetooth devices share links accept as proof of who is in the car.</summary>
    public DbSet<ShareLinkBluetoothDevice> ShareLinkBluetoothDevices => Set<ShareLinkBluetoothDevice>();

    /// <summary>Open, single-use invitations to share a device with another account.</summary>
    public DbSet<AccessInvitation> AccessInvitations => Set<AccessInvitation>();

    /// <summary>Immutable history of every device's remote settings, one row per revision.</summary>
    public DbSet<DeviceConfigVersion> DeviceConfigVersions => Set<DeviceConfigVersion>();

    /// <summary>Named, editable setting presets a schedule's rules select between.</summary>
    public DbSet<DeviceConfigProfile> DeviceConfigProfiles => Set<DeviceConfigProfile>();

    /// <summary>Weekly UTC time windows binding a profile to a stretch of the week.</summary>
    public DbSet<DeviceConfigScheduleRule> DeviceConfigScheduleRules => Set<DeviceConfigScheduleRule>();

    /// <summary>Detected trip start and end times and the user's placement of them; stats are derived on read.</summary>
    public DbSet<Trip> Trips => Set<Trip>();

    /// <summary>Nested, per-device groups of trips, optionally with a live date range.</summary>
    public DbSet<Journey> Journeys => Set<Journey>();

    /// <summary>Place-based rules putting trips that start or end in a circle into a journey; kept as history once ended.</summary>
    public DbSet<JourneyLocationRule> JourneyLocationRules => Set<JourneyLocationRule>();

    /// <summary>Read-only view: every trip with the journey it is in right now, decided in SQL.</summary>
    public DbSet<TripEffectiveJourney> TripEffectiveJourneys => Set<TripEffectiveJourney>();

    /// <summary>Per-device trip detection thresholds (absent row = defaults).</summary>
    public DbSet<DeviceTripSettings> DeviceTripSettings => Set<DeviceTripSettings>();

    /// <summary>Per-device trip worker bookkeeping and lock row.</summary>
    public DbSet<TripDetectionState> TripDetectionStates => Set<TripDetectionState>();

    /// <summary>The single position-id watermark the trip worker scans from.</summary>
    public DbSet<TripDetectionCursor> TripDetectionCursors => Set<TripDetectionCursor>();

    /// <summary>Applies every IEntityTypeConfiguration in this assembly.</summary>
    /// <param name="modelBuilder">Model builder supplied by EF Core.</param>
    protected override void OnModelCreating(ModelBuilder modelBuilder)
    {
        modelBuilder.ApplyConfigurationsFromAssembly(typeof(CarPosDbContext).Assembly);

        modelBuilder
            .HasDbFunction(() => ShareZoneFunctions.Covers(default, default, default))
            .HasName("share_zone_covers");
    }
}

using CarPosAPI.Data;
using CarPosAPI.Dtos;
using Microsoft.EntityFrameworkCore;

namespace CarPosAPI.Services.Bluetooth;

/// <summary>
/// Implements <see cref="IBluetoothFreshnessReader"/>.
///
/// <para>
/// It takes the longest interval of all settings in use rather than the one active this
/// minute. A share link's history is judged with the answer, and fixes must not appear in
/// it and vanish again each time the weekly schedule switches profile.
/// </para>
///
/// Scoped.
/// </summary>
internal sealed class BluetoothFreshnessReader : IBluetoothFreshnessReader
{
    /// <summary>The same factor that makes a pin overdue: one missed report is not news.</summary>
    private const int IntervalFactor = Devices.ReportIntervalCalculator.OverdueIntervalFactor;

    private readonly CarPosDbContext _context;

    /// <summary>Creates the reader.</summary>
    /// <param name="context">Scoped database context.</param>
    public BluetoothFreshnessReader(CarPosDbContext context)
    {
        _context = context;
    }

    /// <inheritdoc />
    public async Task<TimeSpan> ReadAsync(Guid deviceRowId, CancellationToken cancellationToken)
    {
        int? fromRevisions = await BuildRevisionQuery(_context, deviceRowId).MaxAsync(cancellationToken);
        int? fromProfiles = await BuildProfileQuery(_context, deviceRowId).MaxAsync(cancellationToken);

        int intervalSeconds = fromRevisions is null && fromProfiles is null
            ? DeviceConfigRules.DefaultBluetoothIntervalSeconds
            : Math.Max(fromRevisions ?? 0, fromProfiles ?? 0);

        return TimeSpan.FromSeconds((long)intervalSeconds * IntervalFactor);
    }

    /// <summary>
    /// The intervals of the wanted and the confirmed configuration revision. Internal and
    /// static so a test can render it to SQL.
    /// </summary>
    /// <param name="context">The context to query.</param>
    /// <param name="deviceRowId">Internal id of the tracker.</param>
    /// <returns>The query, not yet executed.</returns>
    internal static IQueryable<int?> BuildRevisionQuery(CarPosDbContext context, Guid deviceRowId)
    {
        return
            from device in context.Devices.AsNoTracking()
            where device.Id == deviceRowId
            from revision in context.DeviceConfigVersions.AsNoTracking()
            where revision.DeviceId == device.Id
                && (revision.Version == device.ConfigVersion || revision.Version == device.ConfigAppliedVersion)
            select (int?)revision.BluetoothIntervalSeconds;
    }

    /// <summary>The intervals of the profiles the schedule can switch to, if it is on.</summary>
    /// <param name="context">The context to query.</param>
    /// <param name="deviceRowId">Internal id of the tracker.</param>
    /// <returns>The query, not yet executed.</returns>
    internal static IQueryable<int?> BuildProfileQuery(CarPosDbContext context, Guid deviceRowId)
    {
        return
            from device in context.Devices.AsNoTracking()
            where device.Id == deviceRowId && device.ConfigScheduleEnabled
            from profile in context.DeviceConfigProfiles.AsNoTracking()
            where profile.DeviceId == device.Id
                && (profile.Id == device.ConfigScheduleFallbackProfileId
                    || context.DeviceConfigScheduleRules.Any(rule => rule.ProfileId == profile.Id && rule.IsEnabled))
            select (int?)profile.BluetoothIntervalSeconds;
    }
}

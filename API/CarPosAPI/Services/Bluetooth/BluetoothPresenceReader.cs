using CarPosAPI.Data;
using CarPosAPI.Dtos;
using Microsoft.EntityFrameworkCore;

namespace CarPosAPI.Services.Bluetooth;

/// <summary>
/// Implements <see cref="IBluetoothPresenceReader"/>: fetches the searches around each trip
/// and leaves the rules to <see cref="BluetoothPresenceCalculator"/>. Three queries however
/// many trips are asked for, and none beyond the first for a tracker without the feature.
///
/// Scoped.
/// </summary>
internal sealed class BluetoothPresenceReader : IBluetoothPresenceReader
{
    /// <summary>
    /// How much earlier than a trip's stored start the query looks. The stored start is the
    /// first moving fix; the departure computed from it can be one reporting interval
    /// earlier, and the calculator's lead comes before that. It decides the exact window.
    /// </summary>
    private static readonly TimeSpan s_fetchLead = TimeSpan.FromHours(1);

    private readonly CarPosDbContext _context;

    /// <summary>Creates the reader.</summary>
    /// <param name="context">Scoped database context.</param>
    public BluetoothPresenceReader(CarPosDbContext context)
    {
        _context = context;
    }

    /// <inheritdoc />
    public async Task<Dictionary<long, TripBluetoothDto>> ReadAsync(
        Guid deviceRowId,
        IReadOnlyList<PresenceWindow> windows,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(windows);

        Dictionary<long, TripBluetoothDto> result = new Dictionary<long, TripBluetoothDto>();
        if (windows.Count == 0)
        {
            return result;
        }

        List<KnownBluetoothDevice> devices = await _context.BluetoothDevices
            .AsNoTracking()
            .Where(device => device.DeviceId == deviceRowId)
            .Select(device => new KnownBluetoothDevice(
                device.Id,
                device.Name,
                device.Category,
                device.Protection,
                device.AddedAt,
                device.RemovedAt))
            .ToListAsync(cancellationToken);
        if (devices.Count == 0)
        {
            return result;
        }

        long[] tripIds = windows.Select(window => window.TripId).ToArray();

        Dictionary<long, DateTime?> previousEnds = await BuildPreviousEndQuery(_context, deviceRowId, tripIds)
            .ToDictionaryAsync(row => row.TripId, row => row.PreviousEnd, cancellationToken);

        List<TripSearchRow> rows = await BuildSearchQuery(_context, deviceRowId, tripIds, s_fetchLead)
            .ToListAsync(cancellationToken);
        ILookup<long, TripSearchRow> searchesByTrip = rows.ToLookup(row => row.TripId);

        foreach (PresenceWindow window in windows)
        {
            TripBluetoothDto? description = BluetoothPresenceCalculator.Describe(
                window.Departure,
                window.End,
                previousEnds.GetValueOrDefault(window.TripId),
                searchesByTrip[window.TripId]
                    .Select(row => new SearchRecord(row.OccurredAt, row.Trigger, row.Found))
                    .ToList(),
                devices);
            if (description is not null)
            {
                result[window.TripId] = description;
            }
        }

        return result;
    }

    /// <summary>
    /// The searches near each trip. Joined to the trips in SQL so that a page spanning a year
    /// reads its trips' searches and not the year's. Internal and static so a test can render
    /// it to SQL.
    /// </summary>
    /// <param name="context">The context to query.</param>
    /// <param name="deviceRowId">Internal id of the tracker.</param>
    /// <param name="tripIds">The trips.</param>
    /// <param name="lead">How far before each trip's start to look.</param>
    /// <returns>The query, not yet executed.</returns>
    internal static IQueryable<TripSearchRow> BuildSearchQuery(
        CarPosDbContext context,
        Guid deviceRowId,
        long[] tripIds,
        TimeSpan lead)
    {
        return
            from trip in context.Trips.AsNoTracking()
            where trip.DeviceId == deviceRowId && tripIds.Contains(trip.Id)
            from search in context.BluetoothSearches.AsNoTracking()
            where search.DeviceId == deviceRowId
                // A search without the tracker's own time may have sat on the card for days.
                && search.TimeKnown
                && search.OccurredAt >= trip.StartTime - lead
                && (trip.EndTime == null || search.OccurredAt <= trip.EndTime)
            select new TripSearchRow(
                trip.Id,
                search.OccurredAt,
                search.Trigger,
                search.Sightings.Select(sighting => sighting.BluetoothDeviceId).ToList());
    }

    private static IQueryable<TripPreviousEnd> BuildPreviousEndQuery(
        CarPosDbContext context,
        Guid deviceRowId,
        long[] tripIds)
    {
        return context.Trips
            .AsNoTracking()
            .Where(trip => trip.DeviceId == deviceRowId && tripIds.Contains(trip.Id))
            .Select(trip => new TripPreviousEnd(
                trip.Id,
                context.Trips
                    .Where(earlier => earlier.DeviceId == deviceRowId && earlier.StartTime < trip.StartTime)
                    .OrderByDescending(earlier => earlier.StartTime)
                    .Select(earlier => earlier.EndTime)
                    .FirstOrDefault()));
    }
}

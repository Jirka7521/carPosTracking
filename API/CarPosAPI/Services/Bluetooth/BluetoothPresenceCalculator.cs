using CarPosAPI.Dtos;

namespace CarPosAPI.Services.Bluetooth;

/// <summary>
/// Works out who was in the car on one trip from the searches the tracker made. Pure
/// arithmetic - no database, no clock - so <c>BluetoothPresenceCalculatorTests</c> can hold
/// every rule to account.
/// </summary>
internal static class BluetoothPresenceCalculator
{
    /// <summary>
    /// How long before the departure a search still belongs to the trip. The accelerometer
    /// starts one when somebody gets in, and the engine, the first fix and the pull-out all
    /// come after it.
    /// </summary>
    internal static readonly TimeSpan DepartureLead = TimeSpan.FromMinutes(10);

    /// <summary>Describes one trip.</summary>
    /// <param name="departure">When the car left (UTC).</param>
    /// <param name="end">When the trip ended, or now (UTC).</param>
    /// <param name="previousEnd">When the trip before it ended (UTC), or null.</param>
    /// <param name="searches">The searches around the trip, in any order.</param>
    /// <param name="devices">Every device the tracker has ever known.</param>
    /// <returns>The description, or null when the tracker knew no device at the time.</returns>
    public static TripBluetoothDto? Describe(
        DateTime departure,
        DateTime end,
        DateTime? previousEnd,
        IReadOnlyList<SearchRecord> searches,
        IReadOnlyList<KnownBluetoothDevice> devices)
    {
        ArgumentNullException.ThrowIfNull(searches);
        ArgumentNullException.ThrowIfNull(devices);

        List<SearchRecord> own = searches
            .Where(search => BelongsTo(search, departure, end, previousEnd))
            .OrderBy(search => search.OccurredAt)
            .ToList();

        if (own.Count == 0)
        {
            bool knewAny = devices.Any(device => device.AddedAt <= end
                && (device.RemovedAt is null || device.RemovedAt >= departure));

            return knewAny ? new TripBluetoothDto(TripBluetoothStatusNames.NoData, 0, 0, []) : null;
        }

        List<TripBluetoothDeviceDto> seen = devices
            .Where(device => own.Any(search => search.Found.Contains(device.Id)))
            .Select(device => new TripBluetoothDeviceDto(
                device.Id,
                device.Name,
                device.Category,
                device.Protection,
                own.Count(search => search.Found.Contains(device.Id)),
                Spans(own, device.Id, departure)))
            .OrderBy(device => device.Spans[0].From)
            .ThenBy(device => device.Name, StringComparer.CurrentCultureIgnoreCase)
            .ToList();

        return new TripBluetoothDto(
            seen.Count > 0 ? TripBluetoothStatusNames.Known : TripBluetoothStatusNames.None,
            own.Count,
            own.Count(search => search.Found.Count == 0),
            seen);
    }

    /// <summary>
    /// Whether a search belongs to the trip: during it, or - only for one the car's movement
    /// started - shortly before it. Never one from the trip before, or a phone that got out
    /// at the last stop would vouch for whoever drove on.
    /// </summary>
    /// <param name="search">The search.</param>
    /// <param name="departure">When the car left (UTC).</param>
    /// <param name="end">When the trip ended, or now (UTC).</param>
    /// <param name="previousEnd">When the trip before it ended (UTC), or null.</param>
    /// <returns>True when it does.</returns>
    private static bool BelongsTo(SearchRecord search, DateTime departure, DateTime end, DateTime? previousEnd)
    {
        if (search.OccurredAt > end)
        {
            return false;
        }

        if (search.OccurredAt >= departure)
        {
            return true;
        }

        return string.Equals(search.Trigger, BluetoothSearchTriggerNames.Accelerometer, StringComparison.Ordinal)
            && search.OccurredAt >= departure - DepartureLead
            && (previousEnd is null || search.OccurredAt > previousEnd);
    }

    /// <summary>
    /// Joins neighbouring searches that found the device into spans. One that did not find it
    /// ends the span: from then on nobody knows.
    /// </summary>
    /// <param name="searches">The trip's searches, oldest first.</param>
    /// <param name="deviceId">The device.</param>
    /// <param name="departure">When the car left (UTC); nothing starts earlier.</param>
    /// <returns>The spans, in order; never empty for a device that was found.</returns>
    private static List<TripBluetoothSpanDto> Spans(List<SearchRecord> searches, Guid deviceId, DateTime departure)
    {
        List<TripBluetoothSpanDto> spans = new List<TripBluetoothSpanDto>();
        TripBluetoothSpanDto? open = null;

        foreach (SearchRecord search in searches)
        {
            if (!search.Found.Contains(deviceId))
            {
                if (open is not null)
                {
                    spans.Add(open);
                    open = null;
                }

                continue;
            }

            DateTime at = search.OccurredAt < departure ? departure : search.OccurredAt;
            open = open is null ? new TripBluetoothSpanDto(at, at) : open with { To = at };
        }

        if (open is not null)
        {
            spans.Add(open);
        }

        return spans;
    }
}

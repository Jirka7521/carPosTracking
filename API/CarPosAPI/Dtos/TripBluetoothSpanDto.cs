namespace CarPosAPI.Dtos;

/// <summary>
/// A stretch of a trip during which every search found a device. Both ends are searches, so
/// the device may well have been there somewhat longer - and one search alone is a span of
/// no length.
/// </summary>
/// <param name="From">The first search that found it (UTC), not before the trip's departure.</param>
/// <param name="To">The last search in a row that found it (UTC).</param>
public sealed record TripBluetoothSpanDto(DateTime From, DateTime To);

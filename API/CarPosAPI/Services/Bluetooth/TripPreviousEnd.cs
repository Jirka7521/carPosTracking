namespace CarPosAPI.Services.Bluetooth;

/// <summary>When the trip before a given one ended.</summary>
/// <param name="TripId">The later trip.</param>
/// <param name="PreviousEnd">The earlier trip's end (UTC), or null when there is none.</param>
internal sealed record TripPreviousEnd(long TripId, DateTime? PreviousEnd);

namespace CarPosAPI.Services.Bluetooth;

/// <summary>The time one trip covers, as <c>TripReadService</c> computed it.</summary>
/// <param name="TripId">The trip.</param>
/// <param name="Departure">When the car left (UTC).</param>
/// <param name="End">Its last fix (UTC); for a trip still going, now.</param>
internal sealed record PresenceWindow(long TripId, DateTime Departure, DateTime End);

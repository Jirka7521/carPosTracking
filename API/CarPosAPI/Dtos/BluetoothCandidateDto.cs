namespace CarPosAPI.Dtos;

/// <summary>
/// One nearby device a pairing scan found. Most of these belong to strangers, so they are
/// held in memory for the length of the session, never stored and never logged.
/// </summary>
/// <param name="Number">The number the tracker gave it; what choosing it refers to.</param>
/// <param name="Name">The name it broadcasts, cleaned up, or null when it sends none.</param>
/// <param name="Category">What it says it is - see <see cref="BluetoothCategoryNames"/>.</param>
/// <param name="SignalDbm">Signal strength in dBm (closer to zero is closer by), or null.</param>
/// <param name="CanPair">
/// False for a device that offers no pairing, which could only be recognised by an address
/// anybody can copy.
/// </param>
public sealed record BluetoothCandidateDto(int Number, string? Name, string Category, int? SignalDbm, bool CanPair);

namespace CarPosAPI.Dtos;

/// <summary>
/// The spellings of what made a tracker search for its known Bluetooth devices. The
/// firmware sends these exact words, they are stored as-is in
/// <c>bluetooth_searches.trigger</c>, and the dashboard receives them unchanged.
/// </summary>
public static class BluetoothSearchTriggerNames
{
    /// <summary>The accelerometer felt the car move while it was parked.</summary>
    public const string Accelerometer = "accelerometer";

    /// <summary>The repeat interval elapsed while the car was moving.</summary>
    public const string Interval = "interval";

    /// <summary>Whether a word is part of the vocabulary.</summary>
    /// <param name="value">The word to check.</param>
    /// <returns>True for one of the constants above.</returns>
    public static bool IsKnown(string? value)
    {
        return value is Accelerometer or Interval;
    }
}

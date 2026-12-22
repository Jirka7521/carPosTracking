namespace CarPosAPI.Dtos;

/// <summary>
/// The wire spellings of how hard a known Bluetooth device is to impersonate. Reported by
/// the tracker, which is the only party that saw the pairing; stored as-is in
/// <c>bluetooth_devices.protection</c> and pinned there by a CHECK constraint.
/// </summary>
public static class BluetoothProtectionNames
{
    /// <summary>
    /// Paired with a code both sides showed. Every sighting is an encrypted connection
    /// only the holder of the shared key can make.
    /// </summary>
    public const string Secure = "secure";

    /// <summary>
    /// Paired without a code (headphones have no screen). Sightings are still proved with
    /// the shared key; only the pairing moment itself was open to an attacker nearby.
    /// </summary>
    public const string Weak = "weak";

    /// <summary>
    /// Not paired at all: a tag recognised by its fixed address, which anybody nearby can
    /// read and copy.
    /// </summary>
    public const string Copyable = "copyable";

    /// <summary>Whether a word is part of the vocabulary.</summary>
    /// <param name="value">The word to check.</param>
    /// <returns>True for one of the constants above.</returns>
    public static bool IsKnown(string? value)
    {
        return value is Secure or Weak or Copyable;
    }
}

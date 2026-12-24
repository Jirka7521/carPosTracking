namespace CarPosAPI.Dtos;

/// <summary>
/// The wire spellings of what kind of thing a Bluetooth device is - only an icon and a
/// label to people, never a security decision. Stored as-is in
/// <c>bluetooth_devices.category</c> and pinned there by a CHECK constraint.
/// </summary>
public static class BluetoothCategoryNames
{
    /// <summary>A phone.</summary>
    public const string Phone = "phone";

    /// <summary>A watch or fitness band.</summary>
    public const string Watch = "watch";

    /// <summary>Headphones, earbuds or a speaker.</summary>
    public const string Audio = "audio";

    /// <summary>A key finder or other tag.</summary>
    public const string Tag = "tag";

    /// <summary>A laptop, tablet or desktop computer.</summary>
    public const string Computer = "computer";

    /// <summary>Anything else, and anything that does not say what it is.</summary>
    public const string Other = "other";

    /// <summary>Whether a word is part of the vocabulary.</summary>
    /// <param name="value">The word to check.</param>
    /// <returns>True for one of the constants above.</returns>
    public static bool IsKnown(string? value)
    {
        return value is Phone or Watch or Audio or Tag or Computer or Other;
    }
}

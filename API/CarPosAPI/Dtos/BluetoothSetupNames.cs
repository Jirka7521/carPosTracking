namespace CarPosAPI.Dtos;

/// <summary>The wire spellings of how far a tracker's Bluetooth set-up has got.</summary>
public static class BluetoothSetupNames
{
    /// <summary>No command key yet: the tracker was registered before the feature existed.</summary>
    public const string NeedsKey = "needsKey";

    /// <summary>
    /// The key exists, but the tracker has never announced itself as able to take commands:
    /// it runs older firmware, or firmware built without the key.
    /// </summary>
    public const string NeedsFirmware = "needsFirmware";

    /// <summary>Devices can be paired.</summary>
    public const string Ready = "ready";
}

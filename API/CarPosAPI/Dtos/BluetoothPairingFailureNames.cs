namespace CarPosAPI.Dtos;

/// <summary>The wire spellings of why a pairing session ended without a pairing.</summary>
public static class BluetoothPairingFailureNames
{
    /// <summary>The tracker never answered: asleep, or out of range for the whole wait.</summary>
    public const string TrackerSilent = "trackerSilent";

    /// <summary>Nobody chose a device, or the device did not answer, in time.</summary>
    public const string Timeout = "timeout";

    /// <summary>The codes did not match, or the pairing was declined on the device.</summary>
    public const string Rejected = "rejected";

    /// <summary>The device cannot be recognised later, e.g. a tag that keeps changing its address.</summary>
    public const string NotSupported = "notSupported";

    /// <summary>The tracker already keeps as many devices as it can.</summary>
    public const string LimitReached = "limitReached";

    /// <summary>Anything else that went wrong on the tracker.</summary>
    public const string Error = "error";
}

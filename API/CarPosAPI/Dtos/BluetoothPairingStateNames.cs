namespace CarPosAPI.Dtos;

/// <summary>The wire spellings of where a pairing session stands.</summary>
public static class BluetoothPairingStateNames
{
    /// <summary>No session.</summary>
    public const string Idle = "idle";

    /// <summary>Started here; the tracker has not answered yet - most likely it is asleep.</summary>
    public const string Waiting = "waiting";

    /// <summary>The tracker is looking around and reporting what it sees.</summary>
    public const string Scanning = "scanning";

    /// <summary>A device was chosen; the tracker is pairing with it.</summary>
    public const string Pairing = "pairing";

    /// <summary>Both sides show a code, and a person has to say whether they match.</summary>
    public const string Confirm = "confirm";

    /// <summary>Done: the device is known.</summary>
    public const string Paired = "paired";

    /// <summary>Over without a pairing; see <see cref="BluetoothPairingFailureNames"/>.</summary>
    public const string Failed = "failed";

    /// <summary>Whether a session in this state is still going.</summary>
    /// <param name="state">One of the constants above.</param>
    /// <returns>False for idle, paired and failed.</returns>
    public static bool IsActive(string state)
    {
        return state is Waiting or Scanning or Pairing or Confirm;
    }
}

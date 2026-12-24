namespace CarPosAPI.Dtos;

/// <summary>
/// The commands a tracker accepts on <c>devices/&lt;id&gt;/cmd</c> - the firmware's own words
/// (<c>ESP32/src/bluetooth/BluetoothCommand</c>).
/// </summary>
public static class BluetoothCommandNames
{
    /// <summary>
    /// Start a pairing session, or, when the session named is already running, report where
    /// it stands.
    /// </summary>
    public const string Scan = "bt_scan";

    /// <summary>Pair one of the devices the session found.</summary>
    public const string Pair = "bt_pair";

    /// <summary>The person compared the codes: they match, or they do not.</summary>
    public const string Confirm = "bt_confirm";

    /// <summary>End the session.</summary>
    public const string Cancel = "bt_cancel";

    /// <summary>Forget a known device, key and all.</summary>
    public const string Remove = "bt_remove";
}

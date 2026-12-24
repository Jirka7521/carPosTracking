namespace CarPosAPI.Dtos;

/// <summary>
/// The limits of the known-Bluetooth-device feature, in one place: the request DTOs, the
/// services, the status validator and the database mapping all read them from here.
///
/// <para>
/// <see cref="MaxDevices"/> is a contract with the firmware: the ESP32's Bluetooth stack is
/// built to keep exactly this many pairings (<c>CONFIG_BT_SMP_MAX_BONDS</c>), and pairing one
/// more would silently push out the oldest.
/// </para>
/// </summary>
public static class BluetoothRules
{
    /// <summary>Most known devices one tracker keeps.</summary>
    public const int MaxDevices = 15;

    /// <summary>Longest shared name of a known device.</summary>
    public const int MaxNameLength = 64;

    /// <summary>Longest device-supplied name kept from a pairing scan.</summary>
    public const int MaxCandidateNameLength = 32;

    /// <summary>Most nearby devices one pairing scan shows. The firmware sends no more.</summary>
    public const int MaxCandidates = 20;

    /// <summary>Length of the hex nonce a tracker announces with each connection (16 bytes).</summary>
    public const int CommandNonceLength = 32;
}

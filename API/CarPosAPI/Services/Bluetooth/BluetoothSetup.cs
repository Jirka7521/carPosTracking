using CarPosAPI.Dtos;

namespace CarPosAPI.Services.Bluetooth;

/// <summary>What the database says about a tracker's ability to take Bluetooth commands.</summary>
/// <param name="HasKey">The signing key exists.</param>
/// <param name="HasNonce">The tracker has announced itself as able to take commands.</param>
/// <param name="PublicKeyPem">The public half of the key, or null.</param>
internal sealed record BluetoothSetup(bool HasKey, bool HasNonce, string? PublicKeyPem)
{
    /// <summary>See <see cref="BluetoothSetupNames"/>.</summary>
    public string StateName => !HasKey
        ? BluetoothSetupNames.NeedsKey
        : HasNonce ? BluetoothSetupNames.Ready : BluetoothSetupNames.NeedsFirmware;
}

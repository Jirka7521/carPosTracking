using System.Security.Cryptography;

namespace CarPosAPI.Services.Bluetooth;

/// <summary>
/// The key pair one tracker's Bluetooth commands are signed with: ECDSA P-256 over SHA-256.
///
/// <para>
/// The broker authenticates by password and authorises by topic, so anybody holding the
/// dashboard's broker account could otherwise tell a tracker to pair their own phone. The
/// signature closes that: the tracker acts only on what this server signed.
/// </para>
///
/// <para>
/// A dedicated key rather than the telemetry one, which decrypts - using one key for both
/// signing and decryption is how padding-oracle bugs turn into forgeries.
/// </para>
/// </summary>
internal static class BluetoothCommandKey
{
    /// <summary>
    /// Keeps this blob from being swapped with the same device's telemetry key: the two are
    /// encrypted under the same master key but different associated data. The colon cannot
    /// occur in a device id, so no other device's id can spell it either.
    /// </summary>
    private const string AssociatedDataSuffix = ":command";

    /// <summary>Generates a key pair.</summary>
    /// <returns>Both halves as PEM (SubjectPublicKeyInfo and PKCS#8).</returns>
    public static (string PublicKeyPem, string PrivateKeyPem) Generate()
    {
        using ECDsa key = ECDsa.Create(ECCurve.NamedCurves.nistP256);
        return (key.ExportSubjectPublicKeyInfoPem(), key.ExportPkcs8PrivateKeyPem());
    }

    /// <summary>The associated data the private half is encrypted at rest with.</summary>
    /// <param name="deviceId">The tracker's MQTT identity.</param>
    /// <returns>The associated data string.</returns>
    public static string AssociatedData(string deviceId)
    {
        return deviceId + AssociatedDataSuffix;
    }

    /// <summary>Signs a command payload.</summary>
    /// <param name="privateKeyPem">The private half (PKCS#8 PEM).</param>
    /// <param name="payload">The exact bytes the tracker will verify.</param>
    /// <returns>A DER signature, the form mbedTLS verifies directly.</returns>
    public static byte[] Sign(string privateKeyPem, byte[] payload)
    {
        using ECDsa key = ECDsa.Create();
        key.ImportFromPem(privateKeyPem);
        return key.SignData(payload, HashAlgorithmName.SHA256, DSASignatureFormat.Rfc3279DerSequence);
    }
}

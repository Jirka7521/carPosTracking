using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;
using CarPosAPI.Dtos;
using CarPosAPI.Options;
using CarPosAPI.Services.Bluetooth;
using CarPosAPI.Services.Security;

namespace CarPosAPI.Tests;

/// <summary>
/// The signature a tracker acts on: verifiable with nothing but the public half that went
/// into its firmware, and stored so that it cannot be confused with the telemetry key.
/// </summary>
public sealed class BluetoothCommandKeyTests
{
    [Fact]
    public void ASignatureVerifiesWithThePublicHalfOnly()
    {
        (string publicKeyPem, string privateKeyPem) = BluetoothCommandKey.Generate();
        byte[] payload = Encoding.UTF8.GetBytes("""{"v":1,"device":"GNSS01","cmd":"bt_scan"}""");

        byte[] signature = BluetoothCommandKey.Sign(privateKeyPem, payload);

        using ECDsa verifier = ECDsa.Create();
        verifier.ImportFromPem(publicKeyPem);
        Assert.True(verifier.VerifyData(payload, signature, HashAlgorithmName.SHA256, DSASignatureFormat.Rfc3279DerSequence));

        payload[^2] ^= 1;
        Assert.False(verifier.VerifyData(payload, signature, HashAlgorithmName.SHA256, DSASignatureFormat.Rfc3279DerSequence));
    }

    [Fact]
    public void TheStoredKeyCannotStandInForTheTelemetryKey()
    {
        MasterKeyProtector protector = new MasterKeyProtector(Microsoft.Extensions.Options.Options.Create(
            new DeviceKeyProtectionOptions { MasterKeyBase64 = Convert.ToBase64String(RandomNumberGenerator.GetBytes(32)) }));

        byte[] blob = protector.Protect("key", BluetoothCommandKey.AssociatedData("GNSS01"));

        Assert.Equal("key", protector.Unprotect(blob, BluetoothCommandKey.AssociatedData("GNSS01")));
        Assert.ThrowsAny<CryptographicException>(() => protector.Unprotect(blob, "GNSS01"));
        Assert.ThrowsAny<CryptographicException>(
            () => protector.Unprotect(blob, BluetoothCommandKey.AssociatedData("GNSS02")));
    }

    [Fact]
    public void ACommandIsSpelledTheWayTheFirmwareReadsIt()
    {
        BluetoothCommandDto command = new BluetoothCommandDto(
            BluetoothCommandDto.CurrentFormatVersion,
            "GNSS01",
            "00112233445566778899aabbccddeeff",
            42,
            BluetoothCommandNames.Pair,
            Guid.Parse("3d0c8e0a-6c0f-4b36-b6f0-5d5b3a0b8f2a"),
            3,
            Guid.Parse("6f1c2a54-0b1e-4a77-9d3e-0a5d6b7c8d9e"),
            null);

        string json = JsonSerializer.Serialize(
            command,
            new JsonSerializerOptions { DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull });

        Assert.Equal(
            """{"v":1,"device":"GNSS01","nonce":"00112233445566778899aabbccddeeff","seq":42,"cmd":"bt_pair","session":"3d0c8e0a-6c0f-4b36-b6f0-5d5b3a0b8f2a","candidate":3,"ref":"6f1c2a54-0b1e-4a77-9d3e-0a5d6b7c8d9e"}""",
            json);
    }
}

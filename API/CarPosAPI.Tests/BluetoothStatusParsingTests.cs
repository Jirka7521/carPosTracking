using System.Text.Json;
using CarPosAPI.Dtos;
using CarPosAPI.Options;
using CarPosAPI.Services.Ingest;

namespace CarPosAPI.Tests;

/// <summary>
/// The Bluetooth messages exactly as the firmware sends them, from JSON through
/// <see cref="DeviceStatusValidator"/>. The member names are the contract with
/// <c>ESP32/src/mqtt/StatusPublisher</c>, so they are spelled out here rather than built
/// from the DTO.
/// </summary>
public sealed class BluetoothStatusParsingTests
{
    private const string TopicDeviceId = "GNSS01";
    private const string Phone = "6f1c2a54-0b1e-4a77-9d3e-0a5d6b7c8d9e";
    private const string Watch = "0a4f4d1e-57a5-4a58-8c12-3b1f0f4f7c11";
    private const string Session = "3d0c8e0a-6c0f-4b36-b6f0-5d5b3a0b8f2a";

    private static readonly DateTime s_utcNow = new DateTime(2026, 12, 9, 12, 0, 0, DateTimeKind.Utc);

    private static bool TryValidate(string json, out ValidatedDeviceStatus? status, out DeviceStatusRejectReason reason)
    {
        DeviceStatusPayloadDto payload = JsonSerializer.Deserialize<DeviceStatusPayloadDto>(json)!;
        DeviceStatusValidator validator = new DeviceStatusValidator(
            Microsoft.Extensions.Options.Options.Create(new IngestOptions()));
        return validator.TryValidate(payload, TopicDeviceId, s_utcNow, out status, out reason);
    }

    [Fact]
    public void ASearchThatFoundDevicesIsNormalAndNamesThem()
    {
        Assert.True(TryValidate(
            $$"""{"device":"GNSS01","type":"bluetooth","reason":"found","detail":"accelerometer","bt_found":["{{Phone}}","{{Watch}}","{{Phone}}"],"time_utc":"2026-12-09T11:59:30Z"}""",
            out ValidatedDeviceStatus? status,
            out _));

        Assert.Equal(DeviceEventKindNames.Bluetooth, status!.Event!.Kind);
        Assert.Equal(DeviceEventReasonNames.Found, status.Event.Reason);
        Assert.Equal(DeviceEventSeverityNames.Normal, status.Event.Severity);
        Assert.Equal(BluetoothSearchTriggerNames.Accelerometer, status.BluetoothSearch!.Trigger);
        Assert.Equal([Guid.Parse(Phone), Guid.Parse(Watch)], status.BluetoothSearch.FoundReferences);
        Assert.False(status.IsOnline);
    }

    [Fact]
    public void AnEmptySearchIsAnAlertWhateverItClaimsToHaveFound()
    {
        Assert.True(TryValidate(
            $$"""{"device":"GNSS01","type":"bluetooth","reason":"not_found","detail":"interval","bt_found":["{{Phone}}"]}""",
            out ValidatedDeviceStatus? status,
            out _));

        Assert.Equal(DeviceEventReasonNames.NotFound, status!.Event!.Reason);
        Assert.Equal(DeviceEventSeverityNames.Alert, status.Event.Severity);
        Assert.Empty(status.BluetoothSearch!.FoundReferences);
    }

    [Theory]
    [InlineData("""{"device":"GNSS01","type":"bluetooth","reason":"found"}""", nameof(DeviceStatusRejectReason.MissingField))]
    [InlineData("""{"device":"GNSS01","type":"bluetooth","reason":"found","detail":"boredom"}""", nameof(DeviceStatusRejectReason.UnknownReason))]
    [InlineData("""{"device":"GNSS01","type":"bluetooth","reason":"maybe","detail":"interval"}""", nameof(DeviceStatusRejectReason.UnknownReason))]
    [InlineData("""{"device":"GNSS01","type":"bt_pairing","state":"scanning"}""", nameof(DeviceStatusRejectReason.MissingField))]
    [InlineData("""{"device":"GNSS01","type":"bt_removed","ref":"phone"}""", nameof(DeviceStatusRejectReason.MissingField))]
    public void AMessageThatSaysTooLittleIsRejected(string json, string expected)
    {
        Assert.False(TryValidate(json, out _, out DeviceStatusRejectReason reason));
        Assert.Equal(expected, reason.ToString());
    }

    [Fact]
    public void AnOnlineMessageCarriesTheNonceAndTheKeptDevices()
    {
        Assert.True(TryValidate(
            $$"""{"device":"GNSS01","type":"online","cmd_nonce":"00112233445566778899aabbccddeeff","bt_known":["{{Phone}}","junk",null]}""",
            out ValidatedDeviceStatus? status,
            out _));

        Assert.True(status!.IsOnline);
        Assert.Equal("00112233445566778899aabbccddeeff", status.CommandNonce);
        Assert.Equal([Guid.Parse(Phone)], status.KnownBluetoothReferences!);
    }

    [Fact]
    public void AnEmptyKeptListIsNotTheSameAsNone()
    {
        Assert.True(TryValidate("""{"device":"GNSS01","type":"online","bt_known":[]}""", out ValidatedDeviceStatus? empty, out _));
        Assert.True(TryValidate("""{"device":"GNSS01","type":"online"}""", out ValidatedDeviceStatus? none, out _));

        Assert.Empty(empty!.KnownBluetoothReferences!);
        Assert.Null(none!.KnownBluetoothReferences);
    }

    [Theory]
    [InlineData("00112233445566778899AABBCCDDEEFF")]
    [InlineData("0011")]
    [InlineData("")]
    public void AMalformedNonceReadsAsNoBluetooth(string nonce)
    {
        Assert.Null(BluetoothStatusParser.ParseNonce(nonce));
    }

    [Fact]
    public void AScanListsWhatItFoundCleanedUp()
    {
        Assert.True(TryValidate(
            $$"""
            {"device":"GNSS01","type":"bt_pairing","session":"{{Session}}","state":"scanning","candidates":[
              {"n":0,"name":"Galaxy S24","kind":"phone","rssi":-48,"pairable":true},
              {"n":1,"kind":"toaster","rssi":99},
              {"n":1,"name":"same number again"},
              {"name":"no number"},
              null]}
            """,
            out ValidatedDeviceStatus? status,
            out _));

        Assert.Null(status!.Event);
        Assert.Equal(BluetoothPairingStateNames.Scanning, status.BluetoothPairing!.State);
        Assert.Equal(
            [
                new BluetoothCandidateDto(0, "Galaxy S24", BluetoothCategoryNames.Phone, -48, true),
                new BluetoothCandidateDto(1, null, BluetoothCategoryNames.Other, null, false),
            ],
            status.BluetoothPairing.Candidates!);
    }

    [Theory]
    [InlineData("  Jana's phone ", "Jana's phone")]
    [InlineData("evil\u202Eenohp\u0000\n", "evilenohp")]
    [InlineData("\u200B\u0007", null)]
    [InlineData("0123456789012345678901234567890123456789", "01234567890123456789012345678901")]
    [InlineData("Příliš žluťoučký 🐎", "Příliš žluťoučký 🐎")]
    public void AStrangersDeviceNameIsMadeSafeToShow(string raw, string? expected)
    {
        Assert.Equal(expected, BluetoothStatusParser.CleanName(raw));
    }

    [Theory]
    [InlineData("042917", true)]
    [InlineData("42917", false)]
    [InlineData("04291a", false)]
    public void ACodeHasSixDigitsAndKeepsItsZeros(string code, bool accepted)
    {
        bool valid = TryValidate(
            $$"""{"device":"GNSS01","type":"bt_pairing","session":"{{Session}}","state":"code","ref":"{{Phone}}","code":"{{code}}"}""",
            out ValidatedDeviceStatus? status,
            out _);

        Assert.Equal(accepted, valid);
        Assert.Equal(accepted ? code : null, status?.BluetoothPairing?.Code);
    }

    [Theory]
    [InlineData("secure", BluetoothProtectionNames.Secure)]
    [InlineData("weak", BluetoothProtectionNames.Weak)]
    [InlineData("unbreakable", BluetoothProtectionNames.Copyable)]
    public void AnUnknownProtectionCountsAsNone(string word, string expected)
    {
        Assert.True(TryValidate(
            $$"""{"device":"GNSS01","type":"bt_pairing","session":"{{Session}}","state":"paired","ref":"{{Phone}}","protection":"{{word}}"}""",
            out ValidatedDeviceStatus? status,
            out _));

        Assert.Equal(expected, status!.BluetoothPairing!.Protection);
    }

    [Theory]
    [InlineData("timeout", BluetoothPairingFailureNames.Timeout)]
    [InlineData("rejected", BluetoothPairingFailureNames.Rejected)]
    [InlineData("not_supported", BluetoothPairingFailureNames.NotSupported)]
    [InlineData("limit", BluetoothPairingFailureNames.LimitReached)]
    [InlineData("gremlins", BluetoothPairingFailureNames.Error)]
    public void EveryFailureWordHasAMeaning(string word, string expected)
    {
        Assert.True(TryValidate(
            $$"""{"device":"GNSS01","type":"bt_pairing","session":"{{Session}}","state":"failed","reason":"{{word}}"}""",
            out ValidatedDeviceStatus? status,
            out _));

        Assert.Equal(expected, status!.BluetoothPairing!.Failure);
    }
}

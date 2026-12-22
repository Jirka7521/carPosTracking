using System.Text.Json.Serialization;

namespace CarPosAPI.Dtos;

/// <summary>
/// One nearby device inside a tracker's <c>bt_pairing</c> message, as the firmware
/// serialises it (<c>ESP32/src/mqtt/StatusPublisher</c>). Untrusted twice over: the name
/// was chosen by a stranger's device.
/// </summary>
/// <param name="Number">The number that identifies it within the session.</param>
/// <param name="Name">The name it broadcasts (optional).</param>
/// <param name="Kind">See <see cref="BluetoothCategoryNames"/> (optional).</param>
/// <param name="SignalDbm">Signal strength in dBm (optional).</param>
/// <param name="Pairable">False for a device without pairing, recognisable by address only (optional).</param>
public sealed record BluetoothCandidatePayloadDto(
    [property: JsonPropertyName("n")] int? Number,
    [property: JsonPropertyName("name")] string? Name = null,
    [property: JsonPropertyName("kind")] string? Kind = null,
    [property: JsonPropertyName("rssi")] int? SignalDbm = null,
    [property: JsonPropertyName("pairable")] bool? Pairable = null);

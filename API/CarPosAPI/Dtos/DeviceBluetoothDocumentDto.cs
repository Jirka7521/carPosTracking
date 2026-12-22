using System.Text.Json.Serialization;

namespace CarPosAPI.Dtos;

/// <summary>
/// The <c>bluetooth</c> object inside <see cref="DeviceMotionDocumentDto"/>: how the
/// device looks for its known Bluetooth devices once it moves. Which devices those are is
/// not in here - the device keeps its own pairings, and adding or removing one is a signed
/// command (<c>Services.Bluetooth</c>), never a setting.
///
/// The field names are fixed by the firmware's <c>SettingsCodec</c>.
/// </summary>
/// <param name="Enabled">Whether to search at all.</param>
/// <param name="IntervalSeconds">Seconds between two searches while the vehicle is in use.</param>
/// <param name="SearchSeconds">The longest one search may take.</param>
public sealed record DeviceBluetoothDocumentDto(
    [property: JsonPropertyName("enabled")] bool Enabled,
    [property: JsonPropertyName("interval_s")] int IntervalSeconds,
    [property: JsonPropertyName("search_s")] int SearchSeconds);

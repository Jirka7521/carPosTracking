using System.Text.Json.Serialization;

namespace CarPosAPI.Dtos;

/// <summary>
/// One Bluetooth command as the tracker parses it, before it is signed into a
/// <see cref="SignedCommandDto"/>. Carries no name and no address: the broker can read it.
/// </summary>
/// <param name="FormatVersion">Format version; the firmware refuses one it does not know.</param>
/// <param name="Device">The tracker it is for, so a command cannot be replayed to another one.</param>
/// <param name="Nonce">The nonce the tracker announced with its current connection.</param>
/// <param name="Sequence">Greater than in any earlier command.</param>
/// <param name="Command">See <see cref="BluetoothCommandNames"/>.</param>
/// <param name="Session">The pairing session it belongs to; absent for a removal.</param>
/// <param name="Candidate">For a pairing, the number the tracker gave the device it found.</param>
/// <param name="Reference">
/// The known device's id: the one to store the new pairing under, or the one to forget.
/// </param>
/// <param name="Accept">For a confirmation, whether the codes match.</param>
public sealed record BluetoothCommandDto(
    [property: JsonPropertyName("v")] int FormatVersion,
    [property: JsonPropertyName("device")] string Device,
    [property: JsonPropertyName("nonce")] string Nonce,
    [property: JsonPropertyName("seq")] long Sequence,
    [property: JsonPropertyName("cmd")] string Command,
    [property: JsonPropertyName("session")] Guid? Session,
    [property: JsonPropertyName("candidate")] int? Candidate,
    [property: JsonPropertyName("ref")] Guid? Reference,
    [property: JsonPropertyName("accept")] bool? Accept)
{
    /// <summary>The format this API writes.</summary>
    public const int CurrentFormatVersion = 1;
}

using System.Text.Json.Serialization;

namespace CarPosAPI.Dtos;

/// <summary>
/// What is actually published to <c>devices/&lt;id&gt;/cmd</c>: a command's exact bytes and the
/// server's signature over them. The payload travels as base64, not as nested JSON, so the
/// tracker verifies the very bytes that were signed instead of re-serialising them.
/// </summary>
/// <param name="Payload">Base64 of the UTF-8 JSON of a <see cref="BluetoothCommandDto"/>.</param>
/// <param name="Signature">Base64 of the DER ECDSA P-256 / SHA-256 signature over those bytes.</param>
public sealed record SignedCommandDto(
    [property: JsonPropertyName("payload")] string Payload,
    [property: JsonPropertyName("sig")] string Signature);

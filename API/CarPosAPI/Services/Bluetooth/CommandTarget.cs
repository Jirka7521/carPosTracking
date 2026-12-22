namespace CarPosAPI.Services.Bluetooth;

/// <summary>What <see cref="BluetoothCommandSender"/> reads about the tracker it signs for.</summary>
/// <param name="DeviceId">The tracker's MQTT identity.</param>
/// <param name="Nonce">The nonce of its current connection.</param>
/// <param name="Sequence">The number this command gets.</param>
/// <param name="PrivateKeyCiphertext">The signing key, still encrypted. SECRET.</param>
internal sealed record CommandTarget(string DeviceId, string Nonce, long Sequence, byte[] PrivateKeyCiphertext);

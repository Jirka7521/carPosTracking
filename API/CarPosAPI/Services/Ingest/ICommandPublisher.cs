using CarPosAPI.Dtos;
using MQTTnet;

namespace CarPosAPI.Services.Ingest;

/// <summary>
/// Publishes signed commands to a tracker, on the one broker connection this application
/// owns. Knows nothing about what they say - see <c>Services.Bluetooth.BluetoothCommandSender</c>.
/// </summary>
internal interface ICommandPublisher
{
    /// <summary>Gives the publisher the live client, or takes it away.</summary>
    /// <param name="client">The client, or null when it is about to be disposed.</param>
    void AttachClient(IMqttClient? client);

    /// <summary>Publishes one command. Never throws for a transport fault.</summary>
    /// <param name="deviceId">The tracker's MQTT identity.</param>
    /// <param name="command">The signed command.</param>
    /// <param name="cancellationToken">Cancels the publish.</param>
    /// <returns>True when the broker accepted it - not that the tracker received it.</returns>
    Task<bool> PublishAsync(string deviceId, SignedCommandDto command, CancellationToken cancellationToken);
}

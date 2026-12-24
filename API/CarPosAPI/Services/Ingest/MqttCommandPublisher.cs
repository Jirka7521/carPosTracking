using System.Text.Json;
using CarPosAPI.Dtos;
using MQTTnet;
using MQTTnet.Protocol;

namespace CarPosAPI.Services.Ingest;

/// <summary>
/// Implements <see cref="ICommandPublisher"/>.
///
/// <para>
/// <b>Never retained</b>, unlike settings: a command is bound to the connection the tracker
/// announced, so one replayed on a later connection would be refused anyway. A tracker that
/// was asleep is told again when it next comes online.
/// </para>
///
/// Singleton, like the other publishers.
/// </summary>
internal sealed class MqttCommandPublisher : ICommandPublisher
{
    /// <summary>
    /// Topic prefix for all device topics. Duplicated from <see cref="IngestPipeline"/> and
    /// the other publishers, which keep their own copies - they must stay in step.
    /// </summary>
    private const string TopicPrefix = "devices/";

    /// <summary>Suffix identifying the command topic for a device.</summary>
    private const string CommandTopicSuffix = "/cmd";

    /// <summary>
    /// Upper bound on one publish. Commands also go out from inside the message handler
    /// (when a tracker comes online), so this is the ack's bound, not the settings' one.
    /// </summary>
    private static readonly TimeSpan s_publishTimeout = TimeSpan.FromSeconds(5);

    private readonly ILogger<MqttCommandPublisher> _logger;

    /// <summary>
    /// The live client, or null while disconnected. <c>volatile</c> because it is written by
    /// the ingest service and read from request threads.
    /// </summary>
    private volatile IMqttClient? _client;

    /// <summary>Creates the publisher.</summary>
    /// <param name="logger">Structured logger.</param>
    public MqttCommandPublisher(ILogger<MqttCommandPublisher> logger)
    {
        _logger = logger;
    }

    /// <inheritdoc />
    public void AttachClient(IMqttClient? client)
    {
        _client = client;
    }

    /// <inheritdoc />
    public async Task<bool> PublishAsync(string deviceId, SignedCommandDto command, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(command);

        IMqttClient? client = _client;
        if (client is null || !client.IsConnected)
        {
            _logger.LogWarning(
                "A command for device {DeviceId} was not published - no live broker connection; it is repeated when the device next connects",
                deviceId);
            return false;
        }

        MqttApplicationMessage message = new MqttApplicationMessageBuilder()
            .WithTopic(string.Concat(TopicPrefix, deviceId, CommandTopicSuffix))
            .WithPayload(JsonSerializer.SerializeToUtf8Bytes(command))
            .WithQualityOfServiceLevel(MqttQualityOfServiceLevel.AtLeastOnce)
            .WithRetainFlag(false)
            .Build();

        using CancellationTokenSource timeout = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        timeout.CancelAfter(s_publishTimeout);

        try
        {
            await client.PublishAsync(message, timeout.Token);
            return true;
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            // Request aborted or host shutting down - nothing to report.
            return false;
        }
        catch (Exception exception)
        {
            // Deliberately broad, as in the other publishers: whatever led here is already
            // saved, and no transport fault may turn it into a failed request or a
            // redelivery loop.
            _logger.LogWarning(
                "Publishing a command for device {DeviceId} failed: {ExceptionType}",
                deviceId,
                exception.GetType().Name);
            return false;
        }
    }
}

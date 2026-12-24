using System.Security.Cryptography;
using System.Text.Json;
using System.Text.Json.Serialization;
using CarPosAPI.Data;
using CarPosAPI.Dtos;
using CarPosAPI.Services.Ingest;
using CarPosAPI.Services.Security;
using Microsoft.EntityFrameworkCore;

namespace CarPosAPI.Services.Bluetooth;

/// <summary>
/// Implements <see cref="IBluetoothCommandSender"/>: numbers a command, binds it to the
/// tracker's current connection, signs it with that tracker's key and publishes it.
///
/// <para>
/// One command at a time across the process. The tracker refuses a number that is not
/// higher than the last, so two commands that swapped places on the way out would lose one.
/// </para>
///
/// Singleton; reaches the database through the context factory.
/// </summary>
internal sealed class BluetoothCommandSender : IBluetoothCommandSender, IDisposable
{
    private static readonly JsonSerializerOptions s_jsonOptions = new JsonSerializerOptions
    {
        DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull,
    };

    private readonly IDbContextFactory<CarPosDbContext> _contextFactory;
    private readonly IMasterKeyProtector _protector;
    private readonly ICommandPublisher _publisher;
    private readonly ILogger<BluetoothCommandSender> _logger;
    private readonly SemaphoreSlim _order = new SemaphoreSlim(1, 1);

    /// <summary>Creates the sender.</summary>
    /// <param name="contextFactory">Factory for short-lived contexts (singleton-safe).</param>
    /// <param name="protector">Opens the tracker's signing key.</param>
    /// <param name="publisher">Puts the signed command on the broker.</param>
    /// <param name="logger">Structured logger - device ids and command words only.</param>
    public BluetoothCommandSender(
        IDbContextFactory<CarPosDbContext> contextFactory,
        IMasterKeyProtector protector,
        ICommandPublisher publisher,
        ILogger<BluetoothCommandSender> logger)
    {
        _contextFactory = contextFactory;
        _protector = protector;
        _publisher = publisher;
        _logger = logger;
    }

    /// <inheritdoc />
    public async Task<bool> SendAsync(
        Guid deviceRowId,
        string command,
        Guid? session = null,
        int? candidate = null,
        Guid? reference = null,
        bool? accept = null,
        CancellationToken cancellationToken = default)
    {
        await _order.WaitAsync(cancellationToken);
        try
        {
            CommandTarget? target = await TakeSequenceAsync(deviceRowId, cancellationToken);
            if (target is null)
            {
                return false;
            }

            string privateKeyPem;
            try
            {
                privateKeyPem = _protector.Unprotect(
                    target.PrivateKeyCiphertext,
                    BluetoothCommandKey.AssociatedData(target.DeviceId));
            }
            catch (CryptographicException)
            {
                _logger.LogError(
                    "The command key of device {DeviceId} does not open under the current master key",
                    target.DeviceId);
                return false;
            }

            BluetoothCommandDto payload = new BluetoothCommandDto(
                BluetoothCommandDto.CurrentFormatVersion,
                target.DeviceId,
                target.Nonce,
                target.Sequence,
                command,
                session,
                candidate,
                reference,
                accept);

            byte[] payloadBytes = JsonSerializer.SerializeToUtf8Bytes(payload, s_jsonOptions);
            byte[] signature = BluetoothCommandKey.Sign(privateKeyPem, payloadBytes);

            bool published = await _publisher.PublishAsync(
                target.DeviceId,
                new SignedCommandDto(Convert.ToBase64String(payloadBytes), Convert.ToBase64String(signature)),
                cancellationToken);

            if (published)
            {
                _logger.LogInformation("Sent {Command} to device {DeviceId}", command, target.DeviceId);
            }

            return published;
        }
        finally
        {
            _order.Release();
        }
    }

    /// <summary>Releases the ordering gate.</summary>
    public void Dispose()
    {
        _order.Dispose();
    }

    /// <summary>
    /// Takes the next command number, committed before the command goes out so that no crash
    /// can hand the same number to two different commands.
    /// </summary>
    /// <param name="deviceRowId">Internal id of the tracker.</param>
    /// <param name="cancellationToken">Cancels the database work.</param>
    /// <returns>What to sign with, or null for a tracker that cannot take commands.</returns>
    private async Task<CommandTarget?> TakeSequenceAsync(Guid deviceRowId, CancellationToken cancellationToken)
    {
        await using CarPosDbContext context = await _contextFactory.CreateDbContextAsync(cancellationToken);

        int updated = await context.Devices
            .Where(device => device.Id == deviceRowId
                && device.IsActive
                && device.CommandNonce != null
                && device.CommandPrivateKeyCiphertext != null)
            .ExecuteUpdateAsync(
                setters => setters.SetProperty(device => device.CommandSequence, device => device.CommandSequence + 1),
                cancellationToken);

        if (updated == 0)
        {
            return null;
        }

        return await context.Devices
            .AsNoTracking()
            .Where(device => device.Id == deviceRowId
                && device.CommandNonce != null
                && device.CommandPrivateKeyCiphertext != null)
            .Select(device => new CommandTarget(
                device.DeviceId,
                device.CommandNonce!,
                device.CommandSequence,
                device.CommandPrivateKeyCiphertext!))
            .SingleOrDefaultAsync(cancellationToken);
    }
}

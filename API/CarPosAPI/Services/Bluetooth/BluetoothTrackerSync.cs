using CarPosAPI.Data;
using CarPosAPI.Data.Entities;
using CarPosAPI.Dtos;
using CarPosAPI.Services.Ingest;
using Microsoft.EntityFrameworkCore;

namespace CarPosAPI.Services.Bluetooth;

/// <summary>
/// Implements <see cref="IBluetoothTrackerSync"/>.
///
/// <para>
/// <b>Each connection is a reconciliation.</b> A tracker sleeps most of the time and its
/// board can be swapped or erased, so commands get lost and lists drift apart. Instead of a
/// queue of commands there are two lists - what this server knows and what the tracker says
/// it keeps - and every "online" message closes the difference: what was removed here is
/// removed there, what the tracker keeps unasked is removed too, and what it has lost is
/// marked as needing to be paired again.
/// </para>
///
/// <para>
/// <b>A pairing nobody asked for never sticks.</b> A device becomes known only while a
/// session started on the dashboard is waiting for exactly that id; anything else the
/// tracker reports as paired is told to be forgotten.
/// </para>
///
/// Singleton; reaches the database through the context factory. Never logs a device's name.
/// </summary>
internal sealed class BluetoothTrackerSync : IBluetoothTrackerSync
{
    private readonly IDbContextFactory<CarPosDbContext> _contextFactory;
    private readonly BluetoothPairingStore _sessions;
    private readonly IBluetoothCommandSender _sender;
    private readonly ILogger<BluetoothTrackerSync> _logger;

    /// <summary>Creates the service.</summary>
    /// <param name="contextFactory">Factory for short-lived contexts (singleton-safe).</param>
    /// <param name="sessions">The running pairing sessions.</param>
    /// <param name="sender">Signs and sends commands.</param>
    /// <param name="logger">Structured logger - ids and counts only.</param>
    public BluetoothTrackerSync(
        IDbContextFactory<CarPosDbContext> contextFactory,
        BluetoothPairingStore sessions,
        IBluetoothCommandSender sender,
        ILogger<BluetoothTrackerSync> logger)
    {
        _contextFactory = contextFactory;
        _sessions = sessions;
        _sender = sender;
        _logger = logger;
    }

    /// <inheritdoc />
    public async Task HandleAsync(Guid deviceRowId, ValidatedDeviceStatus status, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(status);

        if (status.IsOnline && status.CommandNonce is not null)
        {
            await ReconcileAsync(deviceRowId, status.KnownBluetoothReferences, cancellationToken);
        }
        else if (status.BluetoothPairing is not null)
        {
            await ApplyPairingAsync(deviceRowId, status.BluetoothPairing, cancellationToken);
        }
        else if (status.ForgottenBluetoothReference is Guid forgotten)
        {
            await MarkErasedAsync(deviceRowId, forgotten, cancellationToken);
        }
    }

    /// <summary>Closes the gap between the two lists, then resumes a waiting pairing session.</summary>
    /// <param name="deviceRowId">Internal id of the tracker.</param>
    /// <param name="kept">The devices the tracker says it keeps, or null when it did not say.</param>
    /// <param name="cancellationToken">Cancels the work.</param>
    /// <returns>A task that completes when every command has been attempted.</returns>
    private async Task ReconcileAsync(
        Guid deviceRowId,
        IReadOnlyList<Guid>? kept,
        CancellationToken cancellationToken)
    {
        BluetoothPairingSession? session = _sessions.Get(deviceRowId, DateTime.UtcNow);

        if (kept is not null)
        {
            // The one device being paired right now: the tracker may already keep it while
            // its "paired" message is still on the way.
            Guid? expected = session is { IsActive: true } ? session.Reference : null;

            IReadOnlyList<Guid> toForget = await CompareAsync(deviceRowId, kept, expected, cancellationToken);
            await BluetoothDeviceRemoval.SendAsync(_sender, deviceRowId, toForget, cancellationToken);
        }

        if (session is { IsActive: true })
        {
            // Also for a session well under way: the tracker answers a scan command for the
            // session it is in by repeating where it stands.
            await _sender.SendAsync(
                deviceRowId,
                BluetoothCommandNames.Scan,
                session.Id,
                cancellationToken: cancellationToken);
        }
    }

    /// <summary>Records what the tracker has lost or erased and finds what it must still erase.</summary>
    /// <param name="deviceRowId">Internal id of the tracker.</param>
    /// <param name="kept">The devices the tracker says it keeps.</param>
    /// <param name="expected">The id of a pairing in progress, or null.</param>
    /// <param name="cancellationToken">Cancels the database work.</param>
    /// <returns>The ids the tracker has to forget.</returns>
    private async Task<IReadOnlyList<Guid>> CompareAsync(
        Guid deviceRowId,
        IReadOnlyList<Guid> kept,
        Guid? expected,
        CancellationToken cancellationToken)
    {
        await using CarPosDbContext context = await _contextFactory.CreateDbContextAsync(cancellationToken);

        // Everything that is either in use or still remembered by the tracker. Long-removed
        // devices the tracker has already erased need no row here.
        List<BluetoothDevice> stored = await context.BluetoothDevices
            .Where(device => device.DeviceId == deviceRowId
                && (device.RemovedAt == null || device.ErasedOnTrackerAt == null || kept.Contains(device.Id)))
            .ToListAsync(cancellationToken);

        DateTime utcNow = DateTime.UtcNow;
        List<Guid> toForget = kept
            .Where(reference => reference != expected && stored.All(device => device.Id != reference))
            .ToList();

        if (toForget.Count > 0)
        {
            _logger.LogWarning(
                "Device {DeviceRowId} keeps {Count} Bluetooth device(s) this server does not know; telling it to forget them",
                deviceRowId,
                toForget.Count);
        }

        foreach (BluetoothDevice device in stored)
        {
            bool isKept = kept.Contains(device.Id);

            if (device.RemovedAt is null)
            {
                device.MissingSince = isKept ? null : device.MissingSince ?? utcNow;
            }
            else if (isKept)
            {
                device.ErasedOnTrackerAt = null;
                toForget.Add(device.Id);
            }
            else
            {
                device.ErasedOnTrackerAt ??= utcNow;
            }
        }

        await context.SaveChangesAsync(cancellationToken);
        return toForget;
    }

    /// <summary>Moves the session the report belongs to one step on.</summary>
    /// <param name="deviceRowId">Internal id of the tracker.</param>
    /// <param name="report">The tracker's report.</param>
    /// <param name="cancellationToken">Cancels the work.</param>
    /// <returns>A task that completes when the report has been acted on.</returns>
    private async Task ApplyPairingAsync(
        Guid deviceRowId,
        ValidatedBluetoothPairing report,
        CancellationToken cancellationToken)
    {
        if (string.Equals(report.State, BluetoothPairingStateNames.Paired, StringComparison.Ordinal))
        {
            await CompletePairingAsync(deviceRowId, report, cancellationToken);
            return;
        }

        _sessions.Advance(deviceRowId, report.Session, DateTime.UtcNow, current => NextStep(current, report));
    }

    /// <summary>
    /// The session after a report other than "paired". Reports and clicks cross on the way,
    /// so one that no longer fits the state is ignored rather than allowed to undo a choice.
    /// </summary>
    /// <param name="current">The session as it stands.</param>
    /// <param name="report">The tracker's report.</param>
    /// <returns>The next state, or null to ignore the report.</returns>
    internal static BluetoothPairingSession? NextStep(
        BluetoothPairingSession current,
        ValidatedBluetoothPairing report)
    {
        bool isScanning = current.State is BluetoothPairingStateNames.Waiting or BluetoothPairingStateNames.Scanning;

        return report.State switch
        {
            BluetoothPairingStateNames.Scanning when isScanning => current with
            {
                State = BluetoothPairingStateNames.Scanning,
                Candidates = report.Candidates ?? current.Candidates,
            },
            BluetoothPairingStateNames.Pairing when !isScanning && report.Reference == current.Reference => current,
            BluetoothPairingStateNames.Confirm when !isScanning && report.Reference == current.Reference => current with
            {
                State = BluetoothPairingStateNames.Confirm,
                Code = report.Code,
            },
            BluetoothPairingStateNames.Failed => current.Fail(report.Failure ?? BluetoothPairingFailureNames.Error),
            _ => null,
        };
    }

    /// <summary>Stores a finished pairing - if a session is waiting for it.</summary>
    /// <param name="deviceRowId">Internal id of the tracker.</param>
    /// <param name="report">The tracker's report.</param>
    /// <param name="cancellationToken">Cancels the work.</param>
    /// <returns>A task that completes when the device is stored, or refused.</returns>
    private async Task CompletePairingAsync(
        Guid deviceRowId,
        ValidatedBluetoothPairing report,
        CancellationToken cancellationToken)
    {
        Guid reference = report.Reference!.Value;
        BluetoothPairingSession? session = _sessions.Get(deviceRowId, DateTime.UtcNow);

        await using CarPosDbContext context = await _contextFactory.CreateDbContextAsync(cancellationToken);

        if (await context.BluetoothDevices.AnyAsync(
                device => device.Id == reference && device.DeviceId == deviceRowId && device.RemovedAt == null,
                cancellationToken))
        {
            return;  // the broker delivered the message twice
        }

        bool isExpected = session is { IsActive: true }
            && session.Id == report.Session
            && session.Reference == reference;

        if (!isExpected || !await MayStillAddAsync(context, deviceRowId, session!.UserId, cancellationToken))
        {
            _logger.LogWarning(
                "Device {DeviceRowId} reported a Bluetooth pairing no session is waiting for; telling it to forget it",
                deviceRowId);
            await _sender.SendAsync(
                deviceRowId,
                BluetoothCommandNames.Remove,
                reference: reference,
                cancellationToken: cancellationToken);
            _sessions.Advance(
                deviceRowId,
                report.Session,
                DateTime.UtcNow,
                current => current.Fail(BluetoothPairingFailureNames.Error));
            return;
        }

        DateTime utcNow = DateTime.UtcNow;
        context.BluetoothDevices.Add(new BluetoothDevice
        {
            Id = reference,
            DeviceId = deviceRowId,
            Name = session.Name,
            Category = session.Category,
            Protection = report.Protection!,
            AddedByUserId = session.UserId,
            AddedAt = utcNow,
        });
        context.DeviceEvents.Add(BluetoothEvents.Create(
            deviceRowId,
            DeviceEventReasonNames.DeviceAdded,
            session.UserId,
            session.Name,
            null,
            utcNow));

        // Both rows in one SaveChanges, which is one transaction.
        await context.SaveChangesAsync(cancellationToken);

        _sessions.Advance(
            deviceRowId,
            report.Session,
            utcNow,
            current => current with
            {
                State = BluetoothPairingStateNames.Paired,
                Code = null,
                Candidates = [],
            });

        _logger.LogInformation(
            "User {UserId} added Bluetooth device {Reference} ({Protection}) to device {DeviceRowId}",
            session.UserId,
            reference,
            report.Protection,
            deviceRowId);
    }

    /// <summary>
    /// Whether the person who started the session could start it now. Minutes have passed:
    /// their access may be gone, or somebody may have filled the last place.
    /// </summary>
    /// <param name="context">An open context.</param>
    /// <param name="deviceRowId">Internal id of the tracker.</param>
    /// <param name="userId">Who started the session.</param>
    /// <param name="cancellationToken">Cancels the database work.</param>
    /// <returns>True when the device may be stored.</returns>
    private static async Task<bool> MayStillAddAsync(
        CarPosDbContext context,
        Guid deviceRowId,
        int userId,
        CancellationToken cancellationToken)
    {
        bool mayModify = await context.Accesses.AnyAsync(
            access => access.DeviceId == deviceRowId
                && access.UserId == userId
                && access.IsActive
                && access.CanModifySettings,
            cancellationToken);

        return mayModify
            && await context.BluetoothDevices.CountAsync(
                device => device.DeviceId == deviceRowId && device.RemovedAt == null,
                cancellationToken) < BluetoothRules.MaxDevices;
    }

    private async Task MarkErasedAsync(Guid deviceRowId, Guid reference, CancellationToken cancellationToken)
    {
        await using CarPosDbContext context = await _contextFactory.CreateDbContextAsync(cancellationToken);

        DateTime utcNow = DateTime.UtcNow;
        await context.BluetoothDevices
            .Where(device => device.Id == reference
                && device.DeviceId == deviceRowId
                && device.RemovedAt != null)
            .ExecuteUpdateAsync(
                setters => setters.SetProperty(device => device.ErasedOnTrackerAt, _ => utcNow),
                cancellationToken);
    }
}

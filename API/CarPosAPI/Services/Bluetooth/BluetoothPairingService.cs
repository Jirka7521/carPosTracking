using CarPosAPI.Data;
using CarPosAPI.Dtos;
using CarPosAPI.Services.Authorization;
using CarPosAPI.Services.Common;
using Microsoft.EntityFrameworkCore;

namespace CarPosAPI.Services.Bluetooth;

/// <summary>
/// Implements <see cref="IBluetoothPairingService"/>: the person's half of a pairing
/// session. The tracker's half - what it found, the code, the result - arrives over MQTT in
/// <see cref="BluetoothTrackerSync"/>, and the two meet in <see cref="BluetoothPairingStore"/>.
///
/// Scoped - it owns a scoped <see cref="CarPosDbContext"/>.
/// </summary>
internal sealed class BluetoothPairingService : IBluetoothPairingService
{
    private readonly CarPosDbContext _context;
    private readonly IDeviceAccessAuthorizer _authorizer;
    private readonly BluetoothPairingStore _sessions;
    private readonly IBluetoothCommandSender _sender;
    private readonly ILogger<BluetoothPairingService> _logger;

    /// <summary>Creates the service.</summary>
    /// <param name="context">Scoped database context.</param>
    /// <param name="authorizer">Resolves the caller's grant on the tracker.</param>
    /// <param name="sessions">The running sessions.</param>
    /// <param name="sender">Signs and sends commands.</param>
    /// <param name="logger">Structured logger - ids only, never what a scan found.</param>
    public BluetoothPairingService(
        CarPosDbContext context,
        IDeviceAccessAuthorizer authorizer,
        BluetoothPairingStore sessions,
        IBluetoothCommandSender sender,
        ILogger<BluetoothPairingService> logger)
    {
        _context = context;
        _authorizer = authorizer;
        _sessions = sessions;
        _sender = sender;
        _logger = logger;
    }

    /// <inheritdoc />
    public async Task<OperationResult<BluetoothPairingDto>> GetAsync(
        int userId,
        string deviceId,
        CancellationToken cancellationToken)
    {
        DeviceAccessContext? access = await _authorizer.ResolveAsync(userId, deviceId, cancellationToken);
        ServiceError? refusal = BluetoothAccessPolicy.CheckManage(access, out OperationOutcome outcome);
        if (refusal is not null)
        {
            return OperationResult<BluetoothPairingDto>.Failed(outcome, refusal);
        }

        return OperationResult<BluetoothPairingDto>.Success(
            ToDto(_sessions.Get(access!.DeviceRowId, DateTime.UtcNow), userId));
    }

    /// <inheritdoc />
    public async Task<OperationResult<BluetoothPairingDto>> StartAsync(
        int userId,
        string deviceId,
        CancellationToken cancellationToken)
    {
        DeviceAccessContext? access = await _authorizer.ResolveAsync(userId, deviceId, cancellationToken);
        ServiceError? refusal = BluetoothAccessPolicy.CheckManage(access, out OperationOutcome outcome);
        if (refusal is not null)
        {
            return OperationResult<BluetoothPairingDto>.Failed(outcome, refusal);
        }

        Guid deviceRowId = access!.DeviceRowId;

        bool isReady = await _context.Devices.AnyAsync(
            device => device.Id == deviceRowId
                && device.CommandNonce != null
                && device.CommandPrivateKeyCiphertext != null,
            cancellationToken);
        if (!isReady)
        {
            return OperationResult<BluetoothPairingDto>.Conflict(
                ErrorCodes.BluetoothNotReady,
                "This device does not support Bluetooth yet. Create its Bluetooth key and install the current firmware.");
        }

        int known = await _context.BluetoothDevices.CountAsync(
            device => device.DeviceId == deviceRowId && device.RemovedAt == null,
            cancellationToken);
        if (known >= BluetoothRules.MaxDevices)
        {
            return OperationResult<BluetoothPairingDto>.Conflict(
                ErrorCodes.BluetoothLimitReached,
                $"This device already knows {BluetoothRules.MaxDevices} Bluetooth devices, the most it can keep. Remove one first.",
                new Dictionary<string, object> { ["limit"] = BluetoothRules.MaxDevices });
        }

        BluetoothPairingSession? session = _sessions.TryStart(deviceRowId, userId, DateTime.UtcNow);
        if (session is null)
        {
            return OperationResult<BluetoothPairingDto>.Conflict(
                ErrorCodes.BluetoothPairingInProgress,
                "Somebody is already adding a Bluetooth device to this device.");
        }

        _logger.LogInformation("User {UserId} started Bluetooth pairing on device {DeviceId}", userId, access.DeviceId);

        // A tracker that is asleep misses this; it is repeated when it next comes online.
        await _sender.SendAsync(
            deviceRowId,
            BluetoothCommandNames.Scan,
            session.Id,
            cancellationToken: cancellationToken);

        return OperationResult<BluetoothPairingDto>.Success(ToDto(session, userId));
    }

    /// <inheritdoc />
    public async Task<OperationResult<BluetoothPairingDto>> SelectAsync(
        int userId,
        string deviceId,
        BluetoothPairingSelectRequestDto request,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(request);

        DeviceAccessContext? access = await _authorizer.ResolveAsync(userId, deviceId, cancellationToken);
        ServiceError? refusal = BluetoothAccessPolicy.CheckManage(access, out OperationOutcome outcome);
        if (refusal is not null)
        {
            return OperationResult<BluetoothPairingDto>.Failed(outcome, refusal);
        }

        BluetoothPairingSession? session = AdvanceOwn(
            access!.DeviceRowId,
            userId,
            current =>
            {
                BluetoothCandidateDto? candidate = current.Candidates
                    .FirstOrDefault(found => found.Number == request.Candidate);

                return candidate is null
                    || !string.Equals(current.State, BluetoothPairingStateNames.Scanning, StringComparison.Ordinal)
                        ? null
                        : current with
                        {
                            State = BluetoothPairingStateNames.Pairing,
                            SelectedCandidate = candidate.Number,
                            Reference = Guid.NewGuid(),
                            Name = request.Name.Trim(),
                            Category = request.Category ?? candidate.Category,
                        };
            });

        if (session is null)
        {
            return StepNotPossible();
        }

        await _sender.SendAsync(
            access.DeviceRowId,
            BluetoothCommandNames.Pair,
            session.Id,
            session.SelectedCandidate,
            session.Reference,
            cancellationToken: cancellationToken);

        return OperationResult<BluetoothPairingDto>.Success(ToDto(session, userId));
    }

    /// <inheritdoc />
    public async Task<OperationResult<BluetoothPairingDto>> ConfirmAsync(
        int userId,
        string deviceId,
        bool codesMatch,
        CancellationToken cancellationToken)
    {
        DeviceAccessContext? access = await _authorizer.ResolveAsync(userId, deviceId, cancellationToken);
        ServiceError? refusal = BluetoothAccessPolicy.CheckManage(access, out OperationOutcome outcome);
        if (refusal is not null)
        {
            return OperationResult<BluetoothPairingDto>.Failed(outcome, refusal);
        }

        BluetoothPairingSession? session = AdvanceOwn(
            access!.DeviceRowId,
            userId,
            current => !string.Equals(current.State, BluetoothPairingStateNames.Confirm, StringComparison.Ordinal)
                ? null
                : codesMatch
                    ? current with { State = BluetoothPairingStateNames.Pairing, Code = null }
                    : current.Fail(BluetoothPairingFailureNames.Rejected));

        if (session is null)
        {
            return StepNotPossible();
        }

        await _sender.SendAsync(
            access.DeviceRowId,
            BluetoothCommandNames.Confirm,
            session.Id,
            reference: session.Reference,
            accept: codesMatch,
            cancellationToken: cancellationToken);

        return OperationResult<BluetoothPairingDto>.Success(ToDto(session, userId));
    }

    /// <inheritdoc />
    public async Task<OperationResult<bool>> CancelAsync(int userId, string deviceId, CancellationToken cancellationToken)
    {
        DeviceAccessContext? access = await _authorizer.ResolveAsync(userId, deviceId, cancellationToken);
        ServiceError? refusal = BluetoothAccessPolicy.CheckManage(access, out OperationOutcome outcome);
        if (refusal is not null)
        {
            return OperationResult<bool>.Failed(outcome, refusal);
        }

        BluetoothPairingSession? session = _sessions.Get(access!.DeviceRowId, DateTime.UtcNow);
        _sessions.Remove(access.DeviceRowId);

        if (session is { IsActive: true })
        {
            await _sender.SendAsync(
                access.DeviceRowId,
                BluetoothCommandNames.Cancel,
                session.Id,
                cancellationToken: cancellationToken);
        }

        return OperationResult<bool>.Success(true);
    }

    /// <summary>Moves the caller's own session one step on.</summary>
    /// <param name="deviceRowId">Internal id of the tracker.</param>
    /// <param name="userId">The authenticated caller.</param>
    /// <param name="step">Computes the next state, or null to refuse.</param>
    /// <returns>The session after the step, or null when it was refused.</returns>
    private BluetoothPairingSession? AdvanceOwn(
        Guid deviceRowId,
        int userId,
        Func<BluetoothPairingSession, BluetoothPairingSession?> step)
    {
        DateTime utcNow = DateTime.UtcNow;
        BluetoothPairingSession? session = _sessions.Get(deviceRowId, utcNow);

        return session is null || session.UserId != userId
            ? null
            : _sessions.Advance(deviceRowId, session.Id, utcNow, step);
    }

    /// <summary>
    /// The one answer to every step that does not fit: no session, somebody else's, expired,
    /// or already further on. The dashboard's reaction is the same - read the session again.
    /// </summary>
    /// <returns>A conflict.</returns>
    private static OperationResult<BluetoothPairingDto> StepNotPossible()
    {
        return OperationResult<BluetoothPairingDto>.Conflict(
            ErrorCodes.BluetoothPairingChanged,
            "The pairing has moved on or ended in the meantime.");
    }

    /// <summary>Maps a session onto its wire shape, hiding the scan from everybody but its owner.</summary>
    /// <param name="session">The session, or null.</param>
    /// <param name="userId">The authenticated caller.</param>
    /// <returns>The DTO.</returns>
    internal static BluetoothPairingDto ToDto(BluetoothPairingSession? session, int userId)
    {
        if (session is null)
        {
            return new BluetoothPairingDto(BluetoothPairingStateNames.Idle, false, null, null, [], null, null, null, null);
        }

        bool isOwner = session.UserId == userId;
        return new BluetoothPairingDto(
            session.State,
            isOwner,
            session.StartedAt,
            session.IsActive ? session.ExpiresAt : null,
            // In the tracker's order, not by signal: a list that reshuffles under the pointer
            // gets the wrong device paired.
            isOwner ? session.Candidates : [],
            isOwner ? session.SelectedCandidate : null,
            isOwner ? session.Code : null,
            session.Failure,
            string.Equals(session.State, BluetoothPairingStateNames.Paired, StringComparison.Ordinal)
                ? session.Reference
                : null);
    }
}

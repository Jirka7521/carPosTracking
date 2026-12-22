using CarPosAPI.Data;
using CarPosAPI.Data.Entities;
using CarPosAPI.Dtos;
using CarPosAPI.Services.Authorization;
using CarPosAPI.Services.Common;
using CarPosAPI.Services.Security;
using Microsoft.EntityFrameworkCore;

namespace CarPosAPI.Services.Bluetooth;

/// <summary>
/// Implements <see cref="IBluetoothDeviceService"/>. Scoped - it owns a scoped
/// <see cref="CarPosDbContext"/>.
/// </summary>
internal sealed class BluetoothDeviceService : IBluetoothDeviceService
{
    private readonly CarPosDbContext _context;
    private readonly IDeviceAccessAuthorizer _authorizer;
    private readonly IBluetoothCommandSender _sender;
    private readonly IMasterKeyProtector _protector;
    private readonly ILogger<BluetoothDeviceService> _logger;

    /// <summary>Creates the service.</summary>
    /// <param name="context">Scoped database context.</param>
    /// <param name="authorizer">Resolves the caller's grant on the tracker.</param>
    /// <param name="sender">Tells the tracker to forget a removed device.</param>
    /// <param name="protector">Encrypts a new command key at rest.</param>
    /// <param name="logger">Structured logger - ids only, never a device's name.</param>
    public BluetoothDeviceService(
        CarPosDbContext context,
        IDeviceAccessAuthorizer authorizer,
        IBluetoothCommandSender sender,
        IMasterKeyProtector protector,
        ILogger<BluetoothDeviceService> logger)
    {
        _context = context;
        _authorizer = authorizer;
        _sender = sender;
        _protector = protector;
        _logger = logger;
    }

    /// <inheritdoc />
    public async Task<OperationResult<BluetoothOverviewDto>> GetAsync(
        int userId,
        string deviceId,
        CancellationToken cancellationToken)
    {
        DeviceAccessContext? access = await _authorizer.ResolveAsync(userId, deviceId, cancellationToken);
        if (access is null)
        {
            return OperationResult<BluetoothOverviewDto>.NotFound(ErrorCodes.NoSuchDevice, "No such device.");
        }

        return OperationResult<BluetoothOverviewDto>.Success(await ReadAsync(access, cancellationToken));
    }

    /// <inheritdoc />
    public async Task<OperationResult<bool>> UpdateAsync(
        int userId,
        string deviceId,
        Guid bluetoothDeviceId,
        BluetoothDeviceUpdateRequestDto request,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(request);

        DeviceAccessContext? access = await _authorizer.ResolveAsync(userId, deviceId, cancellationToken);
        ServiceError? refusal = BluetoothAccessPolicy.CheckManage(access, out OperationOutcome outcome);
        if (refusal is not null)
        {
            return OperationResult<bool>.Failed(outcome, refusal);
        }

        BluetoothDevice? device = await FindAsync(access!.DeviceRowId, bluetoothDeviceId, cancellationToken);
        if (device is null)
        {
            return OperationResult<bool>.NotFound(ErrorCodes.NoSuchBluetoothDevice, "No such Bluetooth device.");
        }

        string name = request.Name.Trim();
        if (!string.Equals(name, device.Name, StringComparison.Ordinal))
        {
            _context.DeviceEvents.Add(BluetoothEvents.Create(
                access.DeviceRowId,
                DeviceEventReasonNames.DeviceRenamed,
                userId,
                name,
                device.Name,
                DateTime.UtcNow));
            device.Name = name;
        }

        device.Category = request.Category;
        await _context.SaveChangesAsync(cancellationToken);

        return OperationResult<bool>.Success(true);
    }

    /// <inheritdoc />
    public async Task<OperationResult<bool>> RemoveAsync(
        int userId,
        string deviceId,
        Guid bluetoothDeviceId,
        CancellationToken cancellationToken)
    {
        DeviceAccessContext? access = await _authorizer.ResolveAsync(userId, deviceId, cancellationToken);
        ServiceError? refusal = BluetoothAccessPolicy.CheckManage(access, out OperationOutcome outcome);
        if (refusal is not null)
        {
            return OperationResult<bool>.Failed(outcome, refusal);
        }

        BluetoothDevice? device = await FindAsync(access!.DeviceRowId, bluetoothDeviceId, cancellationToken);
        if (device is null)
        {
            return OperationResult<bool>.NotFound(ErrorCodes.NoSuchBluetoothDevice, "No such Bluetooth device.");
        }

        BluetoothDeviceRemoval.Stage(_context, device, userId);
        await _context.SaveChangesAsync(cancellationToken);

        _logger.LogInformation(
            "User {UserId} removed Bluetooth device {Reference} from device {DeviceId}",
            userId,
            device.Id,
            access.DeviceId);

        await BluetoothDeviceRemoval.SendAsync(_sender, access.DeviceRowId, [device.Id], cancellationToken);

        return OperationResult<bool>.Success(true);
    }

    /// <inheritdoc />
    public async Task<OperationResult<BluetoothOverviewDto>> CreateCommandKeyAsync(
        int userId,
        string deviceId,
        CancellationToken cancellationToken)
    {
        DeviceAccessContext? access = await _authorizer.ResolveAsync(userId, deviceId, cancellationToken);
        ServiceError? refusal = BluetoothAccessPolicy.CheckManage(access, out OperationOutcome outcome);
        if (refusal is not null)
        {
            return OperationResult<BluetoothOverviewDto>.Failed(outcome, refusal);
        }

        (string publicKeyPem, string privateKeyPem) = BluetoothCommandKey.Generate();
        byte[] ciphertext = _protector.Protect(privateKeyPem, BluetoothCommandKey.AssociatedData(access!.DeviceId));

        // Decided by the database, so two people pressing the button at once end up with one
        // key and both are shown the same one.
        int created = await _context.Devices
            .Where(device => device.Id == access.DeviceRowId && device.CommandPrivateKeyCiphertext == null)
            .ExecuteUpdateAsync(
                setters => setters
                    .SetProperty(device => device.CommandPublicKeyPem, _ => publicKeyPem)
                    .SetProperty(device => device.CommandPrivateKeyCiphertext, _ => ciphertext),
                cancellationToken);

        if (created > 0)
        {
            _logger.LogInformation(
                "User {UserId} created the Bluetooth command key of device {DeviceId}",
                userId,
                access.DeviceId);
        }

        return OperationResult<BluetoothOverviewDto>.Success(await ReadAsync(access, cancellationToken));
    }

    private Task<BluetoothDevice?> FindAsync(Guid deviceRowId, Guid bluetoothDeviceId, CancellationToken cancellationToken)
    {
        return _context.BluetoothDevices.SingleOrDefaultAsync(
            device => device.Id == bluetoothDeviceId
                && device.DeviceId == deviceRowId
                && device.RemovedAt == null,
            cancellationToken);
    }

    private async Task<BluetoothOverviewDto> ReadAsync(DeviceAccessContext access, CancellationToken cancellationToken)
    {
        // Only whether the private half exists is read, never the blob itself.
        BluetoothSetup setup = await _context.Devices
            .AsNoTracking()
            .Where(device => device.Id == access.DeviceRowId)
            .Select(device => new BluetoothSetup(
                device.CommandPrivateKeyCiphertext != null,
                device.CommandNonce != null,
                device.CommandPublicKeyPem))
            .SingleAsync(cancellationToken);

        List<BluetoothDeviceDto> devices = await BuildListQuery(_context, access.DeviceRowId)
            .ToListAsync(cancellationToken);

        return new BluetoothOverviewDto(
            setup.StateName,
            access.Permissions.CanModifySettings ? setup.PublicKeyPem : null,
            BluetoothRules.MaxDevices,
            devices);
    }

    /// <summary>The list query, internal and static so a test can render it to SQL.</summary>
    /// <param name="context">The context to query.</param>
    /// <param name="deviceRowId">Internal id of the tracker.</param>
    /// <returns>The query, not yet executed.</returns>
    internal static IQueryable<BluetoothDeviceDto> BuildListQuery(CarPosDbContext context, Guid deviceRowId)
    {
        return context.BluetoothDevices
            .AsNoTracking()
            .Where(device => device.DeviceId == deviceRowId && device.RemovedAt == null)
            .OrderBy(device => device.AddedAt)
            .ThenBy(device => device.Id)
            .Select(device => new BluetoothDeviceDto(
                device.Id,
                device.Name,
                device.Category,
                device.Protection,
                device.AddedBy == null ? null : device.AddedBy.FirstName + " " + device.AddedBy.LastName,
                device.AddedAt,
                context.BluetoothSightings
                    .Where(sighting => sighting.BluetoothDeviceId == device.Id)
                    .Max(sighting => (DateTime?)sighting.Search!.OccurredAt),
                device.MissingSince));
    }
}

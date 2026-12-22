using CarPosAPI.Dtos;
using CarPosAPI.Services.Common;

namespace CarPosAPI.Services.Bluetooth;

/// <summary>
/// A tracker's known Bluetooth devices: everybody with a grant may read them, and
/// <c>CanModifySettings</c> renames and removes them. Adding is
/// <see cref="IBluetoothPairingService"/>'s.
/// </summary>
public interface IBluetoothDeviceService
{
    /// <summary>Lists the known devices and how far the set-up has got.</summary>
    /// <param name="userId">The authenticated caller.</param>
    /// <param name="deviceId">The tracker's MQTT identity.</param>
    /// <param name="cancellationToken">Cancels the database work.</param>
    /// <returns>The list, or not-found when the tracker is not visible to the caller.</returns>
    Task<OperationResult<BluetoothOverviewDto>> GetAsync(int userId, string deviceId, CancellationToken cancellationToken);

    /// <summary>Changes a known device's shared name and category.</summary>
    /// <param name="userId">The authenticated caller.</param>
    /// <param name="deviceId">The tracker's MQTT identity.</param>
    /// <param name="bluetoothDeviceId">The known device.</param>
    /// <param name="request">The new values.</param>
    /// <param name="cancellationToken">Cancels the database work.</param>
    /// <returns>Success, or why it was refused.</returns>
    Task<OperationResult<bool>> UpdateAsync(
        int userId,
        string deviceId,
        Guid bluetoothDeviceId,
        BluetoothDeviceUpdateRequestDto request,
        CancellationToken cancellationToken);

    /// <summary>Removes a known device, here at once and on the tracker as soon as it is reachable.</summary>
    /// <param name="userId">The authenticated caller.</param>
    /// <param name="deviceId">The tracker's MQTT identity.</param>
    /// <param name="bluetoothDeviceId">The known device.</param>
    /// <param name="cancellationToken">Cancels the database work.</param>
    /// <returns>Success, or why it was refused.</returns>
    Task<OperationResult<bool>> RemoveAsync(
        int userId,
        string deviceId,
        Guid bluetoothDeviceId,
        CancellationToken cancellationToken);

    /// <summary>
    /// Creates the key the tracker checks commands with, for one registered before the
    /// feature existed. Never replaces a key that exists: the firmware in the car has it.
    /// </summary>
    /// <param name="userId">The authenticated caller.</param>
    /// <param name="deviceId">The tracker's MQTT identity.</param>
    /// <param name="cancellationToken">Cancels the database work.</param>
    /// <returns>The overview with the key, or why it was refused.</returns>
    Task<OperationResult<BluetoothOverviewDto>> CreateCommandKeyAsync(
        int userId,
        string deviceId,
        CancellationToken cancellationToken);
}

using CarPosAPI.Dtos;
using CarPosAPI.Services.Common;

namespace CarPosAPI.Services.Bluetooth;

/// <summary>
/// Adding a Bluetooth device from the dashboard, step by step. Every step needs
/// <c>CanModifySettings</c>; choosing and confirming also need to be the person who started.
/// </summary>
public interface IBluetoothPairingService
{
    /// <summary>Where the tracker's pairing session stands.</summary>
    /// <param name="userId">The authenticated caller.</param>
    /// <param name="deviceId">The tracker's MQTT identity.</param>
    /// <param name="cancellationToken">Cancels the database work.</param>
    /// <returns>The session, <c>idle</c> when there is none, or why it was refused.</returns>
    Task<OperationResult<BluetoothPairingDto>> GetAsync(int userId, string deviceId, CancellationToken cancellationToken);

    /// <summary>Starts a session and asks the tracker to look around.</summary>
    /// <param name="userId">The authenticated caller.</param>
    /// <param name="deviceId">The tracker's MQTT identity.</param>
    /// <param name="cancellationToken">Cancels the work.</param>
    /// <returns>The new session, or why it was refused.</returns>
    Task<OperationResult<BluetoothPairingDto>> StartAsync(int userId, string deviceId, CancellationToken cancellationToken);

    /// <summary>Chooses one of the devices found.</summary>
    /// <param name="userId">The authenticated caller.</param>
    /// <param name="deviceId">The tracker's MQTT identity.</param>
    /// <param name="request">Which one, and what to call it.</param>
    /// <param name="cancellationToken">Cancels the work.</param>
    /// <returns>The session, or why it was refused.</returns>
    Task<OperationResult<BluetoothPairingDto>> SelectAsync(
        int userId,
        string deviceId,
        BluetoothPairingSelectRequestDto request,
        CancellationToken cancellationToken);

    /// <summary>Says whether both sides show the same code.</summary>
    /// <param name="userId">The authenticated caller.</param>
    /// <param name="deviceId">The tracker's MQTT identity.</param>
    /// <param name="codesMatch">The person's verdict.</param>
    /// <param name="cancellationToken">Cancels the work.</param>
    /// <returns>The session, or why it was refused.</returns>
    Task<OperationResult<BluetoothPairingDto>> ConfirmAsync(
        int userId,
        string deviceId,
        bool codesMatch,
        CancellationToken cancellationToken);

    /// <summary>Ends the session. Anybody who may start one may end it, so nobody can block the others.</summary>
    /// <param name="userId">The authenticated caller.</param>
    /// <param name="deviceId">The tracker's MQTT identity.</param>
    /// <param name="cancellationToken">Cancels the work.</param>
    /// <returns>Success, also when there was no session.</returns>
    Task<OperationResult<bool>> CancelAsync(int userId, string deviceId, CancellationToken cancellationToken);
}

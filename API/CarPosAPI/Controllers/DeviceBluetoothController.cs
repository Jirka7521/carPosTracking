using CarPosAPI.Dtos;
using CarPosAPI.Services.Auth;
using CarPosAPI.Services.Bluetooth;
using CarPosAPI.Services.Common;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace CarPosAPI.Controllers;

/// <summary>
/// A tracker's known Bluetooth devices, and the pairing session that adds one. Any grant
/// reads the list; everything else needs <c>CanModifySettings</c>. A temporary share link
/// reaches none of it.
/// </summary>
[Route("api/devices/{deviceId}/bluetooth")]
[Authorize]
public sealed class DeviceBluetoothController : ApiControllerBase
{
    private readonly ICurrentUserAccessor _currentUser;
    private readonly IBluetoothDeviceService _devices;
    private readonly IBluetoothPairingService _pairing;

    /// <summary>Creates the controller.</summary>
    /// <param name="currentUser">Supplies the caller's id.</param>
    /// <param name="devices">Reads, renames and removes known devices.</param>
    /// <param name="pairing">Runs the pairing session.</param>
    public DeviceBluetoothController(
        ICurrentUserAccessor currentUser,
        IBluetoothDeviceService devices,
        IBluetoothPairingService pairing)
    {
        _currentUser = currentUser;
        _devices = devices;
        _pairing = pairing;
    }

    /// <summary>Lists the known devices and how far the set-up has got.</summary>
    /// <param name="deviceId">The tracker's MQTT identity.</param>
    /// <param name="cancellationToken">Cancels the request.</param>
    /// <returns>200 with the list; 404 when the tracker is not visible.</returns>
    [HttpGet]
    [ProducesResponseType(typeof(BluetoothOverviewDto), StatusCodes.Status200OK)]
    [ProducesResponseType(StatusCodes.Status404NotFound)]
    public async Task<ActionResult<BluetoothOverviewDto>> GetAsync(string deviceId, CancellationToken cancellationToken)
    {
        int userId = RequireUserId(_currentUser);

        OperationResult<BluetoothOverviewDto> result = await _devices.GetAsync(userId, deviceId, cancellationToken);

        return result.IsSuccess ? Ok(result.Value) : Failure(result);
    }

    /// <summary>Creates the key the tracker checks commands with. Keeps one that exists.</summary>
    /// <param name="deviceId">The tracker's MQTT identity.</param>
    /// <param name="cancellationToken">Cancels the request.</param>
    /// <returns>200 with the overview including the public key; 403, 404 or 409 when refused.</returns>
    [HttpPost("command-key")]
    [ProducesResponseType(typeof(BluetoothOverviewDto), StatusCodes.Status200OK)]
    [ProducesResponseType(StatusCodes.Status403Forbidden)]
    [ProducesResponseType(StatusCodes.Status404NotFound)]
    [ProducesResponseType(StatusCodes.Status409Conflict)]
    public async Task<ActionResult<BluetoothOverviewDto>> CreateCommandKeyAsync(
        string deviceId,
        CancellationToken cancellationToken)
    {
        int userId = RequireUserId(_currentUser);

        OperationResult<BluetoothOverviewDto> result =
            await _devices.CreateCommandKeyAsync(userId, deviceId, cancellationToken);

        return result.IsSuccess ? Ok(result.Value) : Failure(result);
    }

    /// <summary>Changes a known device's shared name and category.</summary>
    /// <param name="deviceId">The tracker's MQTT identity.</param>
    /// <param name="bluetoothDeviceId">The known device.</param>
    /// <param name="request">The new values.</param>
    /// <param name="cancellationToken">Cancels the request.</param>
    /// <returns>204; 400, 403, 404 or 409 when refused.</returns>
    [HttpPut("{bluetoothDeviceId:guid}")]
    [ProducesResponseType(StatusCodes.Status204NoContent)]
    [ProducesResponseType(StatusCodes.Status400BadRequest)]
    [ProducesResponseType(StatusCodes.Status403Forbidden)]
    [ProducesResponseType(StatusCodes.Status404NotFound)]
    [ProducesResponseType(StatusCodes.Status409Conflict)]
    public async Task<IActionResult> UpdateAsync(
        string deviceId,
        Guid bluetoothDeviceId,
        [FromBody] BluetoothDeviceUpdateRequestDto request,
        CancellationToken cancellationToken)
    {
        int userId = RequireUserId(_currentUser);

        OperationResult<bool> result =
            await _devices.UpdateAsync(userId, deviceId, bluetoothDeviceId, request, cancellationToken);

        return result.IsSuccess ? NoContent() : Failure(result);
    }

    /// <summary>Removes a known device. Past trips keep it.</summary>
    /// <param name="deviceId">The tracker's MQTT identity.</param>
    /// <param name="bluetoothDeviceId">The known device.</param>
    /// <param name="cancellationToken">Cancels the request.</param>
    /// <returns>204; 403, 404 or 409 when refused.</returns>
    [HttpDelete("{bluetoothDeviceId:guid}")]
    [ProducesResponseType(StatusCodes.Status204NoContent)]
    [ProducesResponseType(StatusCodes.Status403Forbidden)]
    [ProducesResponseType(StatusCodes.Status404NotFound)]
    [ProducesResponseType(StatusCodes.Status409Conflict)]
    public async Task<IActionResult> RemoveAsync(
        string deviceId,
        Guid bluetoothDeviceId,
        CancellationToken cancellationToken)
    {
        int userId = RequireUserId(_currentUser);

        OperationResult<bool> result =
            await _devices.RemoveAsync(userId, deviceId, bluetoothDeviceId, cancellationToken);

        return result.IsSuccess ? NoContent() : Failure(result);
    }

    /// <summary>Where the pairing session stands; polled while the dialog is open.</summary>
    /// <param name="deviceId">The tracker's MQTT identity.</param>
    /// <param name="cancellationToken">Cancels the request.</param>
    /// <returns>200 with the session (<c>idle</c> when none); 403, 404 or 409 when refused.</returns>
    [HttpGet("pairing")]
    [ProducesResponseType(typeof(BluetoothPairingDto), StatusCodes.Status200OK)]
    [ProducesResponseType(StatusCodes.Status403Forbidden)]
    [ProducesResponseType(StatusCodes.Status404NotFound)]
    [ProducesResponseType(StatusCodes.Status409Conflict)]
    public async Task<ActionResult<BluetoothPairingDto>> GetPairingAsync(
        string deviceId,
        CancellationToken cancellationToken)
    {
        int userId = RequireUserId(_currentUser);

        OperationResult<BluetoothPairingDto> result = await _pairing.GetAsync(userId, deviceId, cancellationToken);

        return result.IsSuccess ? Ok(result.Value) : Failure(result);
    }

    /// <summary>Starts a pairing session.</summary>
    /// <param name="deviceId">The tracker's MQTT identity.</param>
    /// <param name="cancellationToken">Cancels the request.</param>
    /// <returns>200 with the session; 403, 404 or 409 when refused.</returns>
    [HttpPost("pairing")]
    [ProducesResponseType(typeof(BluetoothPairingDto), StatusCodes.Status200OK)]
    [ProducesResponseType(StatusCodes.Status403Forbidden)]
    [ProducesResponseType(StatusCodes.Status404NotFound)]
    [ProducesResponseType(StatusCodes.Status409Conflict)]
    public async Task<ActionResult<BluetoothPairingDto>> StartPairingAsync(
        string deviceId,
        CancellationToken cancellationToken)
    {
        int userId = RequireUserId(_currentUser);

        OperationResult<BluetoothPairingDto> result = await _pairing.StartAsync(userId, deviceId, cancellationToken);

        return result.IsSuccess ? Ok(result.Value) : Failure(result);
    }

    /// <summary>Chooses which of the devices found to pair, and what to call it.</summary>
    /// <param name="deviceId">The tracker's MQTT identity.</param>
    /// <param name="request">The choice.</param>
    /// <param name="cancellationToken">Cancels the request.</param>
    /// <returns>200 with the session; 400, 403, 404 or 409 when refused.</returns>
    [HttpPost("pairing/select")]
    [ProducesResponseType(typeof(BluetoothPairingDto), StatusCodes.Status200OK)]
    [ProducesResponseType(StatusCodes.Status400BadRequest)]
    [ProducesResponseType(StatusCodes.Status403Forbidden)]
    [ProducesResponseType(StatusCodes.Status404NotFound)]
    [ProducesResponseType(StatusCodes.Status409Conflict)]
    public async Task<ActionResult<BluetoothPairingDto>> SelectPairingAsync(
        string deviceId,
        [FromBody] BluetoothPairingSelectRequestDto request,
        CancellationToken cancellationToken)
    {
        int userId = RequireUserId(_currentUser);

        OperationResult<BluetoothPairingDto> result =
            await _pairing.SelectAsync(userId, deviceId, request, cancellationToken);

        return result.IsSuccess ? Ok(result.Value) : Failure(result);
    }

    /// <summary>Says whether both sides show the same code.</summary>
    /// <param name="deviceId">The tracker's MQTT identity.</param>
    /// <param name="request">The verdict.</param>
    /// <param name="cancellationToken">Cancels the request.</param>
    /// <returns>200 with the session; 400, 403, 404 or 409 when refused.</returns>
    [HttpPost("pairing/confirm")]
    [ProducesResponseType(typeof(BluetoothPairingDto), StatusCodes.Status200OK)]
    [ProducesResponseType(StatusCodes.Status400BadRequest)]
    [ProducesResponseType(StatusCodes.Status403Forbidden)]
    [ProducesResponseType(StatusCodes.Status404NotFound)]
    [ProducesResponseType(StatusCodes.Status409Conflict)]
    public async Task<ActionResult<BluetoothPairingDto>> ConfirmPairingAsync(
        string deviceId,
        [FromBody] BluetoothPairingConfirmRequestDto request,
        CancellationToken cancellationToken)
    {
        int userId = RequireUserId(_currentUser);

        OperationResult<BluetoothPairingDto> result =
            await _pairing.ConfirmAsync(userId, deviceId, request.CodesMatch!.Value, cancellationToken);

        return result.IsSuccess ? Ok(result.Value) : Failure(result);
    }

    /// <summary>Ends the pairing session.</summary>
    /// <param name="deviceId">The tracker's MQTT identity.</param>
    /// <param name="cancellationToken">Cancels the request.</param>
    /// <returns>204, also when there was none; 403, 404 or 409 when refused.</returns>
    [HttpDelete("pairing")]
    [ProducesResponseType(StatusCodes.Status204NoContent)]
    [ProducesResponseType(StatusCodes.Status403Forbidden)]
    [ProducesResponseType(StatusCodes.Status404NotFound)]
    [ProducesResponseType(StatusCodes.Status409Conflict)]
    public async Task<IActionResult> CancelPairingAsync(string deviceId, CancellationToken cancellationToken)
    {
        int userId = RequireUserId(_currentUser);

        OperationResult<bool> result = await _pairing.CancelAsync(userId, deviceId, cancellationToken);

        return result.IsSuccess ? NoContent() : Failure(result);
    }
}

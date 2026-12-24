using CarPosAPI.Services.Authorization;
using CarPosAPI.Services.Common;

namespace CarPosAPI.Services.Bluetooth;

/// <summary>
/// Who may change a tracker's known Bluetooth devices, in one place for both services that
/// do. Reading them needs no more than a grant.
/// </summary>
internal static class BluetoothAccessPolicy
{
    /// <summary>Checks that the caller may add, rename and remove known devices.</summary>
    /// <param name="access">The caller's grant, or null when the tracker is not visible to them.</param>
    /// <param name="outcome">What to answer when refused.</param>
    /// <returns>Null when allowed; otherwise why not.</returns>
    public static ServiceError? CheckManage(DeviceAccessContext? access, out OperationOutcome outcome)
    {
        if (access is null)
        {
            outcome = OperationOutcome.NotFound;
            return new ServiceError(ErrorCodes.NoSuchDevice, "No such device.");
        }

        if (!access.Permissions.CanModifySettings)
        {
            outcome = OperationOutcome.Forbidden;
            return new ServiceError(
                ErrorCodes.NoPermissionManageBluetooth,
                "You do not have permission to manage this device's Bluetooth devices.");
        }

        if (!access.IsActive)
        {
            outcome = OperationOutcome.Conflict;
            return new ServiceError(
                ErrorCodes.BluetoothDeviceDeleted,
                "This device has been deleted, so its Bluetooth devices can no longer be changed.");
        }

        outcome = OperationOutcome.Success;
        return null;
    }
}

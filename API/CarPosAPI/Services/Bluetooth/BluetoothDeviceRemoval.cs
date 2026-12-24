using CarPosAPI.Data;
using CarPosAPI.Data.Entities;
using CarPosAPI.Dtos;
using Microsoft.EntityFrameworkCore;

namespace CarPosAPI.Services.Bluetooth;

/// <summary>
/// Removing known Bluetooth devices: the same two halves for one device removed by hand and
/// for all of a person's when their access is taken away.
///
/// <para>
/// <see cref="Stage"/> joins the caller's unit of work; <see cref="SendAsync"/> tells the
/// tracker once that is saved. Only the first has to succeed - from then on the server
/// ignores the device, and the tracker is told again on every connection until it confirms.
/// </para>
/// </summary>
internal static class BluetoothDeviceRemoval
{
    /// <summary>Stages the removal of everything one person added to one tracker.</summary>
    /// <param name="context">The caller's context; not saved here.</param>
    /// <param name="deviceRowId">Internal id of the tracker.</param>
    /// <param name="addedByUserId">Whose devices to remove.</param>
    /// <param name="actorUserId">Who is removing them.</param>
    /// <param name="cancellationToken">Cancels the database work.</param>
    /// <returns>The ids removed, for <see cref="SendAsync"/>.</returns>
    public static async Task<IReadOnlyList<Guid>> StageAddedByAsync(
        CarPosDbContext context,
        Guid deviceRowId,
        int addedByUserId,
        int actorUserId,
        CancellationToken cancellationToken)
    {
        List<BluetoothDevice> devices = await context.BluetoothDevices
            .Where(device => device.DeviceId == deviceRowId
                && device.AddedByUserId == addedByUserId
                && device.RemovedAt == null)
            .ToListAsync(cancellationToken);

        foreach (BluetoothDevice device in devices)
        {
            Stage(context, device, actorUserId);
        }

        return devices.Select(device => device.Id).ToList();
    }

    /// <summary>Stages the removal of one device and its entry in the event log.</summary>
    /// <param name="context">The caller's context; not saved here.</param>
    /// <param name="device">The tracked device.</param>
    /// <param name="actorUserId">Who is removing it.</param>
    public static void Stage(CarPosDbContext context, BluetoothDevice device, int actorUserId)
    {
        DateTime utcNow = DateTime.UtcNow;
        device.RemovedAt = utcNow;
        device.RemovedByUserId = actorUserId;

        context.DeviceEvents.Add(BluetoothEvents.Create(
            device.DeviceId,
            DeviceEventReasonNames.DeviceRemoved,
            actorUserId,
            device.Name,
            null,
            utcNow));
    }

    /// <summary>Tells the tracker to forget devices whose removal has been saved.</summary>
    /// <param name="sender">Signs and sends the commands.</param>
    /// <param name="deviceRowId">Internal id of the tracker.</param>
    /// <param name="references">Ids of the removed devices.</param>
    /// <param name="cancellationToken">Cancels the work.</param>
    /// <returns>A task that completes when every command has been attempted.</returns>
    public static async Task SendAsync(
        IBluetoothCommandSender sender,
        Guid deviceRowId,
        IReadOnlyList<Guid> references,
        CancellationToken cancellationToken)
    {
        foreach (Guid reference in references)
        {
            bool sent = await sender.SendAsync(
                deviceRowId,
                BluetoothCommandNames.Remove,
                reference: reference,
                cancellationToken: cancellationToken);

            if (!sent)
            {
                return;  // no connection now; the next one repeats all of them
            }
        }
    }
}

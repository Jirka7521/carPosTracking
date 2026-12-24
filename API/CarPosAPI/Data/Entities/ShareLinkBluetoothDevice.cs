namespace CarPosAPI.Data.Entities;

/// <summary>
/// One Bluetooth device a <see cref="ShareLink"/> accepts as proof of who is in the car.
/// Any one of a link's devices is enough. Mapped by
/// <see cref="Configurations.ShareLinkBluetoothDeviceConfiguration"/>.
/// </summary>
public sealed class ShareLinkBluetoothDevice
{
    /// <summary>The link (FK, cascade); first half of the key.</summary>
    public Guid ShareLinkId { get; set; }

    /// <summary>Navigation to the link.</summary>
    public ShareLink? ShareLink { get; set; }

    /// <summary>The device (FK, cascade); second half of the key.</summary>
    public Guid BluetoothDeviceId { get; set; }

    /// <summary>Navigation to the device.</summary>
    public BluetoothDevice? BluetoothDevice { get; set; }
}

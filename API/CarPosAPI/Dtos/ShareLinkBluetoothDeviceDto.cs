namespace CarPosAPI.Dtos;

/// <summary>
/// One Bluetooth device a share link accepts, as the link's creator sees it. The name
/// travels along so that a device removed from the tracker since can still be named.
/// </summary>
/// <param name="Id">Its id, as in <see cref="BluetoothDeviceDto"/>.</param>
/// <param name="Name">Its shared name.</param>
/// <param name="IsRemoved">Whether it has been removed from the tracker; it can then no longer be found.</param>
public sealed record ShareLinkBluetoothDeviceDto(Guid Id, string Name, bool IsRemoved);

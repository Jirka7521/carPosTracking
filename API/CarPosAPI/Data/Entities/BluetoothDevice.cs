namespace CarPosAPI.Data.Entities;

/// <summary>
/// A Bluetooth device a tracker recognises - a driver's phone, watch or tag. Mapped by
/// <see cref="Configurations.BluetoothDeviceConfiguration"/>.
///
/// <para>
/// <b>What is not here matters most:</b> neither the pairing key nor the device's Bluetooth
/// address. Both live only in the tracker's own flash, so a leaked database lets nobody
/// impersonate a phone or follow it around. This row and the tracker's copy are tied
/// together by <see cref="Id"/> alone.
/// </para>
///
/// <para>
/// Removal is a soft delete: old trips still have to say who was in the car.
/// </para>
/// </summary>
public sealed class BluetoothDevice
{
    /// <summary>
    /// Primary key, and the reference the tracker stores beside the pairing. Chosen by this
    /// API when it asks the tracker to pair.
    /// </summary>
    public Guid Id { get; set; }

    /// <summary>The tracker that knows it (FK).</summary>
    public Guid DeviceId { get; set; }

    /// <summary>Navigation to the tracker.</summary>
    public Device? Device { get; set; }

    /// <summary>The shared name - one per device, the same for everybody who can see the tracker.</summary>
    public string Name { get; set; } = string.Empty;

    /// <summary><see cref="Dtos.BluetoothCategoryNames"/>.</summary>
    public string Category { get; set; } = string.Empty;

    /// <summary><see cref="Dtos.BluetoothProtectionNames"/>.</summary>
    public string Protection { get; set; } = string.Empty;

    /// <summary>Who added it (FK), or null once that account has been erased.</summary>
    public int? AddedByUserId { get; set; }

    /// <summary>Navigation to the person who added it.</summary>
    public User? AddedBy { get; set; }

    /// <summary>When it was paired (UTC).</summary>
    public DateTime AddedAt { get; set; }

    /// <summary>Who removed it (FK), or null while it is in use or once that account is erased.</summary>
    public int? RemovedByUserId { get; set; }

    /// <summary>Navigation to the person who removed it.</summary>
    public User? RemovedBy { get; set; }

    /// <summary>When it was removed (UTC); null while it is in use.</summary>
    public DateTime? RemovedAt { get; set; }

    /// <summary>
    /// When the tracker confirmed it had forgotten a removed device (UTC). Null while the
    /// tracker still has to be told, which is repeated on each of its connections.
    /// </summary>
    public DateTime? ErasedOnTrackerAt { get; set; }

    /// <summary>
    /// Since when the tracker no longer lists this device although nobody removed it (UTC) -
    /// its flash was wiped, or the board swapped. It has to be paired again.
    /// </summary>
    public DateTime? MissingSince { get; set; }
}

namespace CarPosAPI.Data.Entities;

/// <summary>
/// One known device that answered one <see cref="BluetoothSearch"/>. Mapped by
/// <see cref="Configurations.BluetoothSightingConfiguration"/>.
/// </summary>
public sealed class BluetoothSighting
{
    /// <summary>The search (FK, cascade); first half of the key.</summary>
    public long SearchId { get; set; }

    /// <summary>Navigation to the search.</summary>
    public BluetoothSearch? Search { get; set; }

    /// <summary>The device that answered (FK, cascade); second half of the key.</summary>
    public Guid BluetoothDeviceId { get; set; }

    /// <summary>Navigation to the device that answered.</summary>
    public BluetoothDevice? BluetoothDevice { get; set; }
}

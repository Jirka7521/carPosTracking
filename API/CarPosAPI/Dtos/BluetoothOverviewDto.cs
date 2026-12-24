namespace CarPosAPI.Dtos;

/// <summary>A tracker's known Bluetooth devices and whether more can be added.</summary>
/// <param name="Setup">See <see cref="BluetoothSetupNames"/>.</param>
/// <param name="CommandPublicKeyPem">
/// The key the firmware checks commands with, for <c>Config.h</c>. Public, but only sent to
/// callers who may change settings - like the rest of the firmware configuration.
/// </param>
/// <param name="MaxDevices">Most devices the tracker can keep.</param>
/// <param name="Devices">The known devices, oldest first.</param>
public sealed record BluetoothOverviewDto(
    string Setup,
    string? CommandPublicKeyPem,
    int MaxDevices,
    IReadOnlyList<BluetoothDeviceDto> Devices);

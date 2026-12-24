namespace CarPosAPI.Dtos;

/// <summary>
/// Where a tracker's pairing session stands, polled by the dashboard while its pairing
/// dialog is open.
/// </summary>
/// <param name="State">See <see cref="BluetoothPairingStateNames"/>.</param>
/// <param name="StartedByYou">
/// Whether the caller started it. Only that person sees what was found and may choose; for
/// anybody else the lists below are empty.
/// </param>
/// <param name="StartedAt">When it started (UTC), or null when idle.</param>
/// <param name="ExpiresAt">When it gives up unless something happens first (UTC), or null when over.</param>
/// <param name="Candidates">The nearby devices found so far.</param>
/// <param name="SelectedCandidate">The number of the one being paired, or null.</param>
/// <param name="Code">The code to compare with the one on the device, while confirming.</param>
/// <param name="Failure">See <see cref="BluetoothPairingFailureNames"/>; null unless failed.</param>
/// <param name="PairedDeviceId">The new known device's id, once paired.</param>
public sealed record BluetoothPairingDto(
    string State,
    bool StartedByYou,
    DateTime? StartedAt,
    DateTime? ExpiresAt,
    IReadOnlyList<BluetoothCandidateDto> Candidates,
    int? SelectedCandidate,
    string? Code,
    string? Failure,
    Guid? PairedDeviceId);

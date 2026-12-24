using CarPosAPI.Dtos;

namespace CarPosAPI.Services.Ingest;

/// <summary>A tracker's report on a running pairing session, validated.</summary>
/// <param name="Session">The session it belongs to.</param>
/// <param name="State">The stage reached - see <see cref="BluetoothPairingStateNames"/>.</param>
/// <param name="Candidates">What it has found so far, or null when the message did not say.</param>
/// <param name="Code">The code to compare; present in the confirm state only.</param>
/// <param name="Reference">The id the pairing is stored under; present once one is being made.</param>
/// <param name="Protection">See <see cref="BluetoothProtectionNames"/>; present when paired.</param>
/// <param name="Failure">See <see cref="BluetoothPairingFailureNames"/>; present when failed.</param>
internal sealed record ValidatedBluetoothPairing(
    Guid Session,
    string State,
    IReadOnlyList<BluetoothCandidateDto>? Candidates = null,
    string? Code = null,
    Guid? Reference = null,
    string? Protection = null,
    string? Failure = null);

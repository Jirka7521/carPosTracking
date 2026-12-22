using CarPosAPI.Dtos;

namespace CarPosAPI.Services.Bluetooth;

/// <summary>
/// One attempt to add a Bluetooth device to a tracker, held by
/// <see cref="BluetoothPairingStore"/>. Immutable: every step replaces it.
/// </summary>
/// <param name="Id">The session's id, which every command and report carries.</param>
/// <param name="DeviceRowId">Internal id of the tracker.</param>
/// <param name="UserId">Who started it - the only one who may choose and confirm.</param>
/// <param name="StartedAt">When it started (UTC).</param>
/// <param name="ExpiresAt">When it gives up, or, once over, when it is forgotten (UTC).</param>
internal sealed record BluetoothPairingSession(
    Guid Id,
    Guid DeviceRowId,
    int UserId,
    DateTime StartedAt,
    DateTime ExpiresAt)
{
    /// <summary>See <see cref="BluetoothPairingStateNames"/>.</summary>
    public string State { get; init; } = BluetoothPairingStateNames.Waiting;

    /// <summary>The nearby devices found so far.</summary>
    public IReadOnlyList<BluetoothCandidateDto> Candidates { get; init; } = [];

    /// <summary>The number of the one chosen, or null.</summary>
    public int? SelectedCandidate { get; init; }

    /// <summary>The id the new device gets, decided when one is chosen.</summary>
    public Guid? Reference { get; init; }

    /// <summary>The name the new device gets.</summary>
    public string Name { get; init; } = string.Empty;

    /// <summary>The category the new device gets.</summary>
    public string Category { get; init; } = BluetoothCategoryNames.Other;

    /// <summary>The code to compare, while confirming.</summary>
    public string? Code { get; init; }

    /// <summary>See <see cref="BluetoothPairingFailureNames"/>; null unless failed.</summary>
    public string? Failure { get; init; }

    /// <summary>Whether it is still going.</summary>
    public bool IsActive => BluetoothPairingStateNames.IsActive(State);

    /// <summary>The same session, ended without a pairing.</summary>
    /// <param name="failure">See <see cref="BluetoothPairingFailureNames"/>.</param>
    /// <returns>The failed session, without the strangers' devices it had found.</returns>
    public BluetoothPairingSession Fail(string failure)
    {
        return this with
        {
            State = BluetoothPairingStateNames.Failed,
            Failure = failure,
            Code = null,
            Candidates = [],
        };
    }
}

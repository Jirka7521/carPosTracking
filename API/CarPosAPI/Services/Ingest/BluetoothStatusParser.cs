using System.Diagnostics.CodeAnalysis;
using System.Globalization;
using System.Text;
using System.Text.RegularExpressions;
using CarPosAPI.Dtos;

namespace CarPosAPI.Services.Ingest;

/// <summary>
/// The Bluetooth half of <see cref="DeviceStatusValidator"/>: turns the raw <c>bt_*</c>
/// members of a status message into typed values, and cleans up the names strangers'
/// devices broadcast.
///
/// <para>
/// The firmware's snake_case words stop here, as they do in
/// <see cref="DeviceEventClassifier"/> for events.
/// </para>
/// </summary>
internal static partial class BluetoothStatusParser
{
    /// <summary>The firmware's message type for one search for known devices.</summary>
    public const string SearchType = "bluetooth";

    /// <summary>The firmware's message type for progress of a pairing session.</summary>
    public const string PairingType = "bt_pairing";

    /// <summary>The firmware's message type for "I have forgotten this device".</summary>
    public const string RemovedType = "bt_removed";

    /// <summary>
    /// Most references read from one list. Twice what a tracker can keep: enough to never
    /// cut a real one short, small enough that a garbled one costs nothing.
    /// </summary>
    private const int MaxReferences = 2 * BluetoothRules.MaxDevices;

    /// <summary>Weakest signal a radio can report; anything outside the range is dropped.</summary>
    private const int MinSignalDbm = -127;

    /// <summary>Strongest signal a radio can report.</summary>
    private const int MaxSignalDbm = 20;

    /// <summary>Firmware failure word → API vocabulary. An unknown word reads as a plain error.</summary>
    private static readonly Dictionary<string, string> s_failures =
        new Dictionary<string, string>(StringComparer.Ordinal)
        {
            ["timeout"] = BluetoothPairingFailureNames.Timeout,
            ["rejected"] = BluetoothPairingFailureNames.Rejected,
            ["not_supported"] = BluetoothPairingFailureNames.NotSupported,
            ["limit"] = BluetoothPairingFailureNames.LimitReached,
        };

    /// <summary>Accepts the connection nonce only in exactly the firmware's shape.</summary>
    /// <param name="value">The raw <c>cmd_nonce</c>, or null.</param>
    /// <returns>The nonce, or null - which reads as "cannot take commands".</returns>
    public static string? ParseNonce(string? value)
    {
        return value is not null && NonceRegex().IsMatch(value) ? value : null;
    }

    /// <summary>Reads a list of known-device ids, dropping whatever is not one.</summary>
    /// <param name="values">The raw list, or null.</param>
    /// <returns>The distinct ids, or null when there was no list.</returns>
    public static IReadOnlyList<Guid>? ParseReferences(IReadOnlyList<string?>? values)
    {
        if (values is null)
        {
            return null;
        }

        List<Guid> references = new List<Guid>();
        foreach (string? value in values.Take(MaxReferences))
        {
            if (Guid.TryParse(value, out Guid reference) && !references.Contains(reference))
            {
                references.Add(reference);
            }
        }

        return references;
    }

    /// <summary>Validates a <c>bt_pairing</c> message.</summary>
    /// <param name="payload">The deserialized payload.</param>
    /// <param name="pairing">The validated report when the method returns true.</param>
    /// <returns>False when it names no session or state, or lacks what its state needs.</returns>
    public static bool TryParsePairing(
        DeviceStatusPayloadDto payload,
        [NotNullWhen(true)] out ValidatedBluetoothPairing? pairing)
    {
        pairing = null;

        if (!Guid.TryParse(payload.Session, out Guid session))
        {
            return false;
        }

        Guid? reference = Guid.TryParse(payload.Reference, out Guid parsed) ? parsed : null;

        switch (payload.State)
        {
            case "scanning":
                pairing = new ValidatedBluetoothPairing(
                    session,
                    BluetoothPairingStateNames.Scanning,
                    ParseCandidates(payload.Candidates));
                return true;

            case "pairing":
                pairing = new ValidatedBluetoothPairing(
                    session,
                    BluetoothPairingStateNames.Pairing,
                    Reference: reference);
                return true;

            case "code" when reference is not null
                && payload.Code is not null
                && CodeRegex().IsMatch(payload.Code):
                pairing = new ValidatedBluetoothPairing(
                    session,
                    BluetoothPairingStateNames.Confirm,
                    Code: payload.Code,
                    Reference: reference);
                return true;

            case "paired" when reference is not null:
                pairing = new ValidatedBluetoothPairing(
                    session,
                    BluetoothPairingStateNames.Paired,
                    Reference: reference,
                    // A word this API does not know claims a protection nobody has checked,
                    // so it counts as none.
                    Protection: BluetoothProtectionNames.IsKnown(payload.Protection)
                        ? payload.Protection
                        : BluetoothProtectionNames.Copyable);
                return true;

            case "failed":
                pairing = new ValidatedBluetoothPairing(
                    session,
                    BluetoothPairingStateNames.Failed,
                    Failure: payload.Reason is not null
                        && s_failures.TryGetValue(payload.Reason, out string? failure)
                            ? failure
                            : BluetoothPairingFailureNames.Error);
                return true;

            default:
                return false;
        }
    }

    /// <summary>
    /// Makes a device-supplied name safe to show: no control characters, no invisible
    /// formatting (a right-to-left override can make one name read as another), no more
    /// than <see cref="BluetoothRules.MaxCandidateNameLength"/> characters.
    /// </summary>
    /// <param name="name">The name as broadcast, or null.</param>
    /// <returns>The cleaned name, or null when nothing readable is left.</returns>
    internal static string? CleanName(string? name)
    {
        if (name is null)
        {
            return null;
        }

        StringBuilder cleaned = new StringBuilder(BluetoothRules.MaxCandidateNameLength);
        foreach (Rune rune in name.EnumerateRunes())
        {
            UnicodeCategory category = Rune.GetUnicodeCategory(rune);
            if (rune == Rune.ReplacementChar
                || category is UnicodeCategory.Control
                    or UnicodeCategory.Format
                    or UnicodeCategory.LineSeparator
                    or UnicodeCategory.ParagraphSeparator
                    or UnicodeCategory.PrivateUse
                    or UnicodeCategory.OtherNotAssigned)
            {
                continue;
            }

            if (cleaned.Length + rune.Utf16SequenceLength > BluetoothRules.MaxCandidateNameLength)
            {
                break;
            }

            cleaned.Append(rune.ToString());
        }

        string result = cleaned.ToString().Trim();
        return result.Length == 0 ? null : result;
    }

    private static List<BluetoothCandidateDto>? ParseCandidates(IReadOnlyList<BluetoothCandidatePayloadDto?>? values)
    {
        if (values is null)
        {
            return null;
        }

        List<BluetoothCandidateDto> candidates = new List<BluetoothCandidateDto>();
        foreach (BluetoothCandidatePayloadDto? value in values.Take(BluetoothRules.MaxCandidates))
        {
            if (value?.Number is not int number
                || number < 0
                || candidates.Any(candidate => candidate.Number == number))
            {
                continue;
            }

            candidates.Add(new BluetoothCandidateDto(
                number,
                CleanName(value.Name),
                BluetoothCategoryNames.IsKnown(value.Kind) ? value.Kind! : BluetoothCategoryNames.Other,
                value.SignalDbm is >= MinSignalDbm and <= MaxSignalDbm ? value.SignalDbm : null,
                value.Pairable ?? false));
        }

        return candidates;
    }

    /// <summary>16 random bytes in lower-case hex.</summary>
    [GeneratedRegex("^[0-9a-f]{32}$")]
    private static partial Regex NonceRegex();

    /// <summary>Bluetooth's numeric comparison code: always six digits, leading zeros included.</summary>
    [GeneratedRegex("^[0-9]{6}$")]
    private static partial Regex CodeRegex();
}

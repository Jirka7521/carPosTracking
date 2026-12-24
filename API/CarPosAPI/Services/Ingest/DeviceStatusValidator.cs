using System.Globalization;
using System.Text.RegularExpressions;
using CarPosAPI.Data.Configurations;
using CarPosAPI.Dtos;
using CarPosAPI.Options;
using Microsoft.Extensions.Options;

namespace CarPosAPI.Services.Ingest;

/// <summary>
/// Semantic validation of decrypted status payloads — the status-topic counterpart of
/// <see cref="PositionValidator"/>.
///
/// <para>
/// Strict about what makes a message meaningful (who sent it, what type, which reason),
/// lenient about everything else: an out-of-range battery or a garbled timestamp is
/// dropped to null and the event is kept. A "battery low" that arrives with a bad
/// battery figure is still a battery-low event, and losing it to a field that was only
/// ever decoration would defeat the point of having it.
/// </para>
///
/// <para>
/// Every bound mirrors a CHECK constraint in <see cref="DeviceEventConfiguration"/>, so
/// nothing that passes here can die on insert.
/// </para>
/// </summary>
internal sealed partial class DeviceStatusValidator
{
    /// <summary>Battery floor — 0 is the "charging" sentinel, as in positions.</summary>
    public const int MinBatteryPct = 0;

    /// <summary>Battery ceiling.</summary>
    public const int MaxBatteryPct = 100;

    /// <summary>
    /// How far back a device's clock may plausibly sit. Offline, wake and motion events
    /// said out of range wait on the device's SD card and arrive late — but a month late
    /// is far likelier a clock gone wrong than a month out of range. The event then falls
    /// back to its receive time.
    /// </summary>
    public const int MaxDeviceTimeAgeDays = 30;

    private readonly IngestOptions _options;

    /// <summary>Creates the validator with the configured clock-skew allowance.</summary>
    /// <param name="options">Validated ingest limits.</param>
    public DeviceStatusValidator(IOptions<IngestOptions> options)
    {
        _options = options.Value;
    }

    /// <summary>Validates and classifies one decrypted status payload.</summary>
    /// <param name="payload">The deserialized inner payload.</param>
    /// <param name="topicDeviceId">Device id taken from the MQTT topic.</param>
    /// <param name="utcNow">Current UTC time (parameter for testability).</param>
    /// <param name="status">The validated status when the method returns true.</param>
    /// <param name="reason">Why validation failed when the method returns false.</param>
    /// <returns><c>true</c> when the payload is acceptable.</returns>
    public bool TryValidate(
        DeviceStatusPayloadDto payload,
        string topicDeviceId,
        DateTime utcNow,
        out ValidatedDeviceStatus? status,
        out DeviceStatusRejectReason reason)
    {
        status = null;

        if (payload.Device is null || payload.Type is null)
        {
            reason = DeviceStatusRejectReason.MissingField;
            return false;
        }

        // Envelopes sealed for device A but replayed onto device B's status topic die
        // here, exactly as they would on the telemetry topic.
        if (!string.Equals(payload.Device, topicDeviceId, StringComparison.Ordinal))
        {
            reason = DeviceStatusRejectReason.DeviceMismatch;
            return false;
        }

        bool isOnline;
        DeviceEventClassification? classification;
        ValidatedBluetoothSearch? search = null;
        ValidatedBluetoothPairing? pairing = null;
        Guid? forgotten = null;
        if (string.Equals(payload.Type, DeviceEventClassifier.OnlineType, StringComparison.Ordinal))
        {
            isOnline = true;
            // An unknown or routine reset cause simply records no restart.
            classification = DeviceEventClassifier.ClassifyRestart(payload.ResetReason);
        }
        else if (string.Equals(payload.Type, DeviceEventClassifier.OfflineType, StringComparison.Ordinal))
        {
            isOnline = false;
            if (payload.Reason is null)
            {
                reason = DeviceStatusRejectReason.MissingField;
                return false;
            }

            // An offline message without a reason we understand has nothing to say: the
            // dashboard could only show "offline because <something>".
            if (!DeviceEventClassifier.TryClassifyOffline(payload.Reason, out classification))
            {
                reason = DeviceStatusRejectReason.UnknownReason;
                return false;
            }
        }
        else if (string.Equals(payload.Type, DeviceEventClassifier.WakeType, StringComparison.Ordinal)
            || string.Equals(payload.Type, DeviceEventClassifier.MotionType, StringComparison.Ordinal))
        {
            // Neither says anything about the connection — a wake or a motion step may
            // have happened hours ago, out of range, and only now come off the card — so
            // neither moves the online time. Like an offline, the reason IS the message.
            isOnline = false;
            if (payload.Reason is null)
            {
                reason = DeviceStatusRejectReason.MissingField;
                return false;
            }

            bool known = string.Equals(payload.Type, DeviceEventClassifier.WakeType, StringComparison.Ordinal)
                ? DeviceEventClassifier.TryClassifyWake(payload.Reason, out classification)
                : DeviceEventClassifier.TryClassifyMotion(payload.Reason, out classification);
            if (!known)
            {
                reason = DeviceStatusRejectReason.UnknownReason;
                return false;
            }
        }
        else if (string.Equals(payload.Type, BluetoothStatusParser.SearchType, StringComparison.Ordinal))
        {
            isOnline = false;
            if (payload.Reason is null || payload.Detail is null)
            {
                reason = DeviceStatusRejectReason.MissingField;
                return false;
            }

            // The trigger decides whether a search just before a departure belongs to the
            // trip, so unlike an error's detail it is not decoration that may be dropped.
            if (!DeviceEventClassifier.TryClassifyBluetooth(payload.Reason, out classification)
                || !BluetoothSearchTriggerNames.IsKnown(payload.Detail))
            {
                reason = DeviceStatusRejectReason.UnknownReason;
                return false;
            }

            search = new ValidatedBluetoothSearch(
                payload.Detail,
                // The outcome word wins over a list that contradicts it.
                string.Equals(classification.Reason, DeviceEventReasonNames.Found, StringComparison.Ordinal)
                    ? BluetoothStatusParser.ParseReferences(payload.FoundBluetoothReferences) ?? []
                    : []);
        }
        else if (string.Equals(payload.Type, BluetoothStatusParser.PairingType, StringComparison.Ordinal))
        {
            isOnline = false;
            classification = null;
            if (!BluetoothStatusParser.TryParsePairing(payload, out pairing))
            {
                reason = DeviceStatusRejectReason.MissingField;
                return false;
            }
        }
        else if (string.Equals(payload.Type, BluetoothStatusParser.RemovedType, StringComparison.Ordinal))
        {
            isOnline = false;
            classification = null;
            if (!Guid.TryParse(payload.Reference, out Guid reference))
            {
                reason = DeviceStatusRejectReason.MissingField;
                return false;
            }

            forgotten = reference;
        }
        else
        {
            reason = DeviceStatusRejectReason.UnknownType;
            return false;
        }

        status = new ValidatedDeviceStatus(
            isOnline,
            classification,
            ParseDeviceTime(payload.TimeUtc, utcNow),
            payload.BatteryPct >= MinBatteryPct && payload.BatteryPct <= MaxBatteryPct
                ? payload.BatteryPct
                : null,
            // Zero means "unknown" on the device side; anything past the longest
            // reporting interval is not a sleep this firmware can take.
            payload.SleepSeconds > 0 && payload.SleepSeconds <= DeviceConfigRules.MaxIntervalSeconds
                ? payload.SleepSeconds
                : null,
            payload.Detail is not null && DetailRegex().IsMatch(payload.Detail)
                ? payload.Detail
                : null,
            isOnline ? BluetoothStatusParser.ParseNonce(payload.CommandNonce) : null,
            isOnline ? BluetoothStatusParser.ParseReferences(payload.KnownBluetoothReferences) : null,
            search,
            pairing,
            forgotten);
        reason = DeviceStatusRejectReason.None;
        return true;
    }

    /// <summary>
    /// Parses the device's optional timestamp, in exactly the firmware's shape, and
    /// keeps it only when it is plausible. Null rather than a rejection: the event's
    /// time is the server's receive time regardless.
    /// </summary>
    /// <param name="timeUtc">The raw <c>time_utc</c>, or null.</param>
    /// <param name="utcNow">Current UTC time.</param>
    /// <returns>The instant (Kind Utc), or null.</returns>
    private DateTime? ParseDeviceTime(string? timeUtc, DateTime utcNow)
    {
        if (timeUtc is null)
        {
            return null;
        }

        bool parsed = DateTime.TryParseExact(
            timeUtc,
            PositionValidator.FixTimeFormat,
            CultureInfo.InvariantCulture,
            DateTimeStyles.AssumeUniversal | DateTimeStyles.AdjustToUniversal,
            out DateTime deviceTime);
        if (!parsed)
        {
            return null;
        }

        DateTime earliest = utcNow.AddDays(-MaxDeviceTimeAgeDays);
        DateTime latest = utcNow.AddMinutes(_options.MaxFutureClockSkewMinutes);
        return deviceTime >= earliest && deviceTime <= latest ? deviceTime : null;
    }

    /// <summary>The firmware's detail codes — short, lowercase, machine-readable.</summary>
    [GeneratedRegex("^[a-z0-9_]{1,32}$")]
    private static partial Regex DetailRegex();
}

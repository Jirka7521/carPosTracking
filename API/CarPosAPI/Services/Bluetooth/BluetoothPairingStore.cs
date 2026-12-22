using CarPosAPI.Dtos;

namespace CarPosAPI.Services.Bluetooth;

/// <summary>
/// The running pairing sessions, one per tracker at most.
///
/// <para>
/// <b>In memory on purpose.</b> A scan lists every Bluetooth device in range, and most of
/// them belong to people who have nothing to do with this system. Their names exist here for
/// the minutes a pairing takes and are never written anywhere. The price - a restart of the
/// API ends a pairing in progress - is one press of a button.
/// </para>
///
/// Singleton and thread-safe: request threads and the MQTT handler both use it.
/// </summary>
internal sealed class BluetoothPairingStore
{
    /// <summary>
    /// How long a session waits for a tracker that is asleep. Long enough for any ordinary
    /// reporting interval; beyond it nobody is standing next to the car any more.
    /// </summary>
    internal static readonly TimeSpan WaitingLifetime = TimeSpan.FromMinutes(60);

    /// <summary>How long a session survives without any step once the tracker has answered.</summary>
    internal static readonly TimeSpan ActiveLifetime = TimeSpan.FromMinutes(5);

    /// <summary>How long the outcome stays readable, for a dashboard that polls.</summary>
    internal static readonly TimeSpan OutcomeLifetime = TimeSpan.FromMinutes(5);

    private readonly object _gate = new object();

    private readonly Dictionary<Guid, BluetoothPairingSession> _sessions =
        new Dictionary<Guid, BluetoothPairingSession>();

    /// <summary>Starts a session unless one is already running on the tracker.</summary>
    /// <param name="deviceRowId">Internal id of the tracker.</param>
    /// <param name="userId">Who starts it.</param>
    /// <param name="utcNow">Current UTC time.</param>
    /// <returns>The new session, or null when one is running.</returns>
    public BluetoothPairingSession? TryStart(Guid deviceRowId, int userId, DateTime utcNow)
    {
        lock (_gate)
        {
            if (Current(deviceRowId, utcNow) is { IsActive: true })
            {
                return null;
            }

            BluetoothPairingSession session = new BluetoothPairingSession(
                Guid.NewGuid(),
                deviceRowId,
                userId,
                utcNow,
                utcNow + WaitingLifetime);
            _sessions[deviceRowId] = session;
            return session;
        }
    }

    /// <summary>The tracker's session, running or just ended.</summary>
    /// <param name="deviceRowId">Internal id of the tracker.</param>
    /// <param name="utcNow">Current UTC time.</param>
    /// <returns>The session, or null.</returns>
    public BluetoothPairingSession? Get(Guid deviceRowId, DateTime utcNow)
    {
        lock (_gate)
        {
            return Current(deviceRowId, utcNow);
        }
    }

    /// <summary>Moves a running session one step on, and gives it a fresh lifetime.</summary>
    /// <param name="deviceRowId">Internal id of the tracker.</param>
    /// <param name="sessionId">The session the step belongs to; any other is left alone.</param>
    /// <param name="utcNow">Current UTC time.</param>
    /// <param name="step">
    /// Returns the next state, or null to refuse. Runs under the lock, so it must only
    /// compute.
    /// </param>
    /// <returns>The session after the step, or null when nothing changed.</returns>
    public BluetoothPairingSession? Advance(
        Guid deviceRowId,
        Guid sessionId,
        DateTime utcNow,
        Func<BluetoothPairingSession, BluetoothPairingSession?> step)
    {
        ArgumentNullException.ThrowIfNull(step);

        lock (_gate)
        {
            BluetoothPairingSession? current = Current(deviceRowId, utcNow);
            if (current is null || current.Id != sessionId || !current.IsActive)
            {
                return null;
            }

            BluetoothPairingSession? next = step(current);
            if (next is null)
            {
                return null;
            }

            next = next with { ExpiresAt = utcNow + (next.IsActive ? ActiveLifetime : OutcomeLifetime) };
            _sessions[deviceRowId] = next;
            return next;
        }
    }

    /// <summary>Ends and forgets the tracker's session, whatever its state.</summary>
    /// <param name="deviceRowId">Internal id of the tracker.</param>
    public void Remove(Guid deviceRowId)
    {
        lock (_gate)
        {
            _sessions.Remove(deviceRowId);
        }
    }

    /// <summary>
    /// Reads a session, letting time act on it first: a running one past its expiry has
    /// failed, an ended one is forgotten. Callers hold the lock.
    /// </summary>
    /// <param name="deviceRowId">Internal id of the tracker.</param>
    /// <param name="utcNow">Current UTC time.</param>
    /// <returns>The session as it stands now, or null.</returns>
    private BluetoothPairingSession? Current(Guid deviceRowId, DateTime utcNow)
    {
        if (!_sessions.TryGetValue(deviceRowId, out BluetoothPairingSession? session) || utcNow < session.ExpiresAt)
        {
            return session;
        }

        if (!session.IsActive || utcNow >= session.ExpiresAt + OutcomeLifetime)
        {
            _sessions.Remove(deviceRowId);
            return null;
        }

        BluetoothPairingSession failed = session.Fail(
            string.Equals(session.State, BluetoothPairingStateNames.Waiting, StringComparison.Ordinal)
                ? BluetoothPairingFailureNames.TrackerSilent
                : BluetoothPairingFailureNames.Timeout) with
        {
            ExpiresAt = session.ExpiresAt + OutcomeLifetime,
        };
        _sessions[deviceRowId] = failed;
        return failed;
    }
}

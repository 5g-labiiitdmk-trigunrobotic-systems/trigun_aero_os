using TrigunAeroOS.Domain.Common;

namespace TrigunAeroOS.Domain.Connections;

/// <summary>
/// Connection lifecycle (blueprint 7.2). "Connected" means the transport is open and frames
/// decode; it says nothing about the vehicle's health or readiness (section 3.3).
/// </summary>
public enum ConnectionState
{
    Disconnected,
    Connecting,
    Connected,

    /// <summary>Open, but no valid telemetry recently or many bad frames.</summary>
    Degraded,
    Disconnecting,

    /// <summary>The transport failed and automatic reconnection gave up. Needs a person to act.</summary>
    Faulted,
}

/// <summary>Explicit allowed transitions instead of scattered flags (blueprint 7.2).</summary>
public static class ConnectionTransitions
{
    private static readonly HashSet<(ConnectionState From, ConnectionState To)> Allowed =
    [
        (ConnectionState.Disconnected, ConnectionState.Connecting),
        (ConnectionState.Faulted, ConnectionState.Connecting),
        (ConnectionState.Connecting, ConnectionState.Connected),
        (ConnectionState.Connecting, ConnectionState.Faulted),
        (ConnectionState.Connecting, ConnectionState.Disconnecting),
        (ConnectionState.Connected, ConnectionState.Degraded),
        (ConnectionState.Degraded, ConnectionState.Connected),
        (ConnectionState.Connected, ConnectionState.Connecting),
        (ConnectionState.Degraded, ConnectionState.Connecting),
        (ConnectionState.Connected, ConnectionState.Disconnecting),
        (ConnectionState.Degraded, ConnectionState.Disconnecting),
        (ConnectionState.Connected, ConnectionState.Faulted),
        (ConnectionState.Degraded, ConnectionState.Faulted),
        (ConnectionState.Disconnecting, ConnectionState.Disconnected),
        (ConnectionState.Faulted, ConnectionState.Disconnected),
    ];

    public static bool IsAllowed(ConnectionState from, ConnectionState to) => Allowed.Contains((from, to));

    public static void Ensure(ConnectionState from, ConnectionState to)
    {
        if (!IsAllowed(from, to))
        {
            throw new DomainValidationException($"Connection cannot go from {from} to {to}.");
        }
    }
}

/// <summary>
/// Bounded retries with exponential backoff and full jitter (blueprint 7.2), so a lost link
/// does not spin and several stations do not retry in lock-step.
/// </summary>
public sealed record ReconnectPolicy(int MaxAttempts, TimeSpan BaseDelay, TimeSpan MaxDelay)
{
    public static ReconnectPolicy Default { get; } = new(5, TimeSpan.FromMilliseconds(500), TimeSpan.FromSeconds(30));

    public static ReconnectPolicy Never { get; } = new(0, TimeSpan.Zero, TimeSpan.Zero);

    /// <summary>Delay before attempt <paramref name="attempt"/> (1-based). <paramref name="unitRandom"/> is in [0, 1).</summary>
    public TimeSpan DelayFor(int attempt, double unitRandom)
    {
        ArgumentOutOfRangeException.ThrowIfLessThan(attempt, 1);
        var ceiling = BaseDelay.Ticks * Math.Pow(2, Math.Min(attempt - 1, 30));
        var capped = Math.Min(ceiling, MaxDelay.Ticks);
        return TimeSpan.FromTicks((long)(capped * Math.Clamp(unitRandom, 0, 1)));
    }
}

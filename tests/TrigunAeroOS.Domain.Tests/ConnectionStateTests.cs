using TrigunAeroOS.Domain.Common;
using TrigunAeroOS.Domain.Connections;

namespace TrigunAeroOS.Domain.Tests;

public sealed class ConnectionStateTests
{
    [Fact]
    public void Every_state_can_eventually_reach_disconnected()
    {
        foreach (var state in Enum.GetValues<ConnectionState>())
        {
            Assert.True(Reaches(state, ConnectionState.Disconnected), $"{state} is a dead end");
        }
    }

    [Fact]
    public void Ensure_throws_for_an_undefined_transition() =>
        Assert.Throws<DomainValidationException>(() => ConnectionTransitions.Ensure(ConnectionState.Disconnected, ConnectionState.Degraded));

    [Fact]
    public void Never_policy_does_not_retry() => Assert.Equal(0, ReconnectPolicy.Never.MaxAttempts);

    [Fact]
    public void Jitter_stays_between_zero_and_the_capped_delay()
    {
        var policy = ReconnectPolicy.Default;
        var random = new Random(42);
        for (var attempt = 1; attempt <= 20; attempt++)
        {
            var delay = policy.DelayFor(attempt, random.NextDouble());
            Assert.InRange(delay, TimeSpan.Zero, policy.MaxDelay);
        }
    }

    private static bool Reaches(ConnectionState from, ConnectionState to)
    {
        var seen = new HashSet<ConnectionState> { from };
        var queue = new Queue<ConnectionState>([from]);
        while (queue.TryDequeue(out var s))
        {
            if (s == to)
            {
                return true;
            }

            foreach (var next in Enum.GetValues<ConnectionState>().Where(n => ConnectionTransitions.IsAllowed(s, n) && seen.Add(n)))
            {
                queue.Enqueue(next);
            }
        }

        return false;
    }
}

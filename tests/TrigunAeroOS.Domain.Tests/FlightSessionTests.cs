using TrigunAeroOS.Domain.Common;
using TrigunAeroOS.Domain.FlightSessions;
using static TrigunAeroOS.Domain.Tests.TestTime;

namespace TrigunAeroOS.Domain.Tests;

public sealed class FlightSessionTests
{
    private static FlightSession NewSession() =>
        FlightSession.Start(Guid.NewGuid(), Guid.NewGuid(), Guid.NewGuid(), FlightSessionSource.Simulator, T0);

    [Fact]
    public void Starts_recording_without_end_time()
    {
        var s = NewSession();

        Assert.Equal(FlightSessionStatus.Recording, s.Status);
        Assert.Null(s.EndedAtUtc);
    }

    [Fact]
    public void Complete_sets_end_time()
    {
        var s = NewSession();
        s.Complete(T0.AddMinutes(10));

        Assert.Equal(FlightSessionStatus.Completed, s.Status);
        Assert.Equal(T0.AddMinutes(10), s.EndedAtUtc);
    }

    [Fact]
    public void Cannot_end_before_start()
    {
        Assert.Throws<DomainValidationException>(() => NewSession().Complete(T0.AddSeconds(-1)));
    }

    [Fact]
    public void Interrupted_session_never_gets_end_before_start_even_with_clock_skew()
    {
        var s = NewSession();
        s.MarkInterrupted(T0.AddMinutes(-5));

        Assert.Equal(FlightSessionStatus.Interrupted, s.Status);
        Assert.Equal(T0, s.EndedAtUtc);
    }

    [Fact]
    public void Only_allowed_transitions_succeed()
    {
        var completed = NewSession();
        completed.Complete(T0.AddMinutes(1));
        Assert.Throws<DomainValidationException>(() => completed.MarkInterrupted(T0.AddMinutes(2)));
        Assert.Throws<DomainValidationException>(() => completed.MarkRecovered(0));

        var interrupted = NewSession();
        interrupted.MarkInterrupted(T0.AddMinutes(1));
        interrupted.MarkRecovered(0);
        Assert.Equal(FlightSessionStatus.Recovered, interrupted.Status);
        Assert.Throws<DomainValidationException>(() => interrupted.Complete(T0.AddMinutes(2)));
    }

    [Fact]
    public void Rehydrate_rejects_end_before_start()
    {
        Assert.Throws<DomainValidationException>(() =>
            FlightSession.Rehydrate(Guid.NewGuid(), Guid.NewGuid(), Guid.NewGuid(), FlightSessionSource.Live, FlightSessionStatus.Completed, T0, T0.AddSeconds(-1)));
    }
}

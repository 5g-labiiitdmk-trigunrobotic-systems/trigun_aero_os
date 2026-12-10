using Microsoft.Extensions.Time.Testing;
using TrigunAeroOS.Application.Telemetry;
using TrigunAeroOS.Domain.Telemetry;

namespace TrigunAeroOS.Infrastructure.Tests.Telemetry;

/// <summary>Freshness and validity of the latest-state cache (blueprint 7.3, TEL-005).</summary>
public sealed class TelemetryStateTests
{
    private static readonly TimeSpan Skew = TimeSpan.FromSeconds(5);

    private readonly FakeTimeProvider _time = new(new DateTimeOffset(2026, 12, 5, 9, 0, 0, TimeSpan.Zero));

    private TelemetryState NewState() =>
        new(_time, f => f == TelemetryField.BatteryRemaining ? TimeSpan.FromSeconds(10) : TimeSpan.FromSeconds(2));

    private TelemetrySample Sample() => new() { ProtocolId = "test/1", ReceivedAtUtc = _time.GetUtcNow(), IsHeartbeat = true };

    private static void Apply(TelemetryState state, TelemetrySample s) => state.Apply(s, TelemetrySampleValidator.Check(s, Skew, TimeSpan.FromSeconds(30)));

    [Fact]
    public void Before_any_data_everything_is_unknown()
    {
        var snapshot = NewState().Snapshot();
        Assert.Equal(TelemetryHealth.NoData, snapshot.Health);
        Assert.All(snapshot.Fields.Values, f => Assert.Equal(TelemetryValidity.Unknown, f.Validity));
    }

    [Fact]
    public void Fields_go_stale_on_their_own_timers_and_keep_their_last_value()
    {
        var state = NewState();
        Apply(state, Sample() with { Latitude = 10, Longitude = 20, BatteryRemainingPercent = 80 });
        Assert.Equal(TelemetryHealth.Fresh, state.Snapshot().Health);

        _time.Advance(TimeSpan.FromSeconds(3));
        var snapshot = state.Snapshot();
        Assert.Equal(TelemetryValidity.Stale, snapshot[TelemetryField.Position].Validity);
        Assert.Equal(10, snapshot[TelemetryField.Position].Position!.Value.Latitude);
        Assert.Equal(TelemetryValidity.Valid, snapshot[TelemetryField.BatteryRemaining].Validity);
        Assert.Equal(TelemetryHealth.Stale, snapshot.Health);
        Assert.Equal(TimeSpan.FromSeconds(3), snapshot[TelemetryField.Position].Age);

        _time.Advance(TimeSpan.FromSeconds(8));
        Assert.Equal(TelemetryValidity.Stale, state.Snapshot()[TelemetryField.BatteryRemaining].Validity);
    }

    [Fact]
    public void An_invalid_field_hides_its_value_and_does_not_count_as_fresh_data()
    {
        var state = NewState();
        Apply(state, Sample() with { IsHeartbeat = false, HeadingDegrees = 650 });

        var snapshot = state.Snapshot();
        Assert.Equal(TelemetryValidity.Invalid, snapshot[TelemetryField.Heading].Validity);
        Assert.Null(snapshot[TelemetryField.Heading].Value);
        Assert.Equal(TelemetryHealth.NoData, snapshot.Health);
    }

    [Fact]
    public void A_later_good_value_replaces_an_invalid_one()
    {
        var state = NewState();
        Apply(state, Sample() with { HeadingDegrees = 650 });
        Apply(state, Sample() with { HeadingDegrees = 90 });
        Assert.Equal(90, state.Snapshot()[TelemetryField.Heading].Value);
    }

    [Fact]
    public void Wall_clock_jumps_do_not_change_freshness()
    {
        var clock = new SplitClock();
        var state = new TelemetryState(clock, _ => TimeSpan.FromSeconds(2));
        Apply(state, new TelemetrySample { ProtocolId = "test/1", ReceivedAtUtc = clock.GetUtcNow(), GroundSpeedMetersPerSecond = 5 });

        clock.WallClock = clock.WallClock.AddHours(-1); // user or NTP sets the clock back
        clock.Ticks += TimeSpan.FromSeconds(5).Ticks * clock.TimestampFrequency / TimeSpan.TicksPerSecond;
        Assert.Equal(TelemetryValidity.Stale, state.Snapshot()[TelemetryField.GroundSpeed].Validity);

        Apply(state, new TelemetrySample { ProtocolId = "test/1", ReceivedAtUtc = clock.GetUtcNow(), GroundSpeedMetersPerSecond = 6 });
        clock.WallClock = clock.WallClock.AddHours(2); // and forward again
        Assert.Equal(TelemetryValidity.Valid, state.Snapshot()[TelemetryField.GroundSpeed].Validity);
    }

    /// <summary>Wall clock and monotonic clock moved separately, as they can be on a real PC.</summary>
    private sealed class SplitClock : TimeProvider
    {
        public DateTimeOffset WallClock { get; set; } = new(2026, 12, 5, 9, 0, 0, TimeSpan.Zero);

        public long Ticks { get; set; } = 1_000_000;

        public override DateTimeOffset GetUtcNow() => WallClock;

        public override long GetTimestamp() => Ticks;
    }

    [Fact]
    public void Reset_forgets_everything()
    {
        var state = NewState();
        Apply(state, Sample() with { GroundSpeedMetersPerSecond = 5 });
        state.Reset();
        Assert.Equal(TelemetryValidity.Unknown, state.Snapshot()[TelemetryField.GroundSpeed].Validity);
        Assert.Equal(TelemetryHealth.NoData, state.Snapshot().Health);
    }
}

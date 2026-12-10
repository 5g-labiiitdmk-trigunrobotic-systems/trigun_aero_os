using System.Diagnostics;
using TrigunAeroOS.Application.Abstractions.Persistence;
using TrigunAeroOS.Application.FlightLogs;
using TrigunAeroOS.Application.Replay;
using TrigunAeroOS.Application.Security;
using TrigunAeroOS.Application.Telemetry;
using TrigunAeroOS.Domain.Telemetry;
using TrigunAeroOS.Domain.Users;
using TrigunAeroOS.Infrastructure.Tests.Persistence;
using static TrigunAeroOS.Infrastructure.Tests.FlightLogs.FlightRig;

namespace TrigunAeroOS.Infrastructure.Tests.FlightLogs;

/// <summary>Blueprint 13.3 "Replay" scenarios.</summary>
public sealed class SessionReplayTests
{
    private static readonly DateTimeOffset T0 = TestDatabase.T0;

    private static async Task<List<ReplayFrame>> PlayAsync(SessionReplay replay)
    {
        var frames = new List<ReplayFrame>();
        var run = replay.RunAsync(Ct);
        await foreach (var frame in replay.Frames.ReadAllAsync())
        {
            frames.Add(frame);
        }

        await run;
        return frames;
    }

    [Fact]
    public async Task Frames_play_in_sender_time_order_with_the_index_breaking_ties()
    {
        await using var rig = await FlightRig.CreateAsync();
        var id = await rig.SeedSessionAsync(
        [
            Sample(T0, source: T0.AddMilliseconds(300)),       // index 0, sent last
            Sample(T0.AddMilliseconds(10), source: T0.AddMilliseconds(100)),
            Sample(T0.AddMilliseconds(20), source: T0.AddMilliseconds(200)),
            Sample(T0.AddMilliseconds(200)),                    // no sender time: falls back to receive time, ties with index 2
        ]);

        await using var replay = await rig.Replay.OpenAsync(id, Ct);
        replay.Speed = SessionReplay.MaxSpeed;
        var frames = await PlayAsync(replay);

        Assert.Equal([1L, 2, 3, 0], frames.Select(f => f.Index));
        Assert.All(frames, f => Assert.True(f.IsReplay));
        Assert.Equal(ReplayState.Finished, replay.State);
        Assert.Equal(4, replay.Published);
        Assert.Equal(T0.AddMilliseconds(300), replay.Position);
    }

    [Fact]
    public async Task Long_gaps_are_shortened_so_a_replay_never_sits_idle()
    {
        await using var rig = await FlightRig.CreateAsync();
        var id = await rig.SeedSessionAsync([Sample(T0), Sample(T0.AddHours(1)), Sample(T0.AddHours(1).AddSeconds(1))]);
        await using var replay = await rig.Replay.OpenAsync(id, Ct);
        replay.Speed = SessionReplay.MaxSpeed;

        var watch = Stopwatch.StartNew();
        var frames = await PlayAsync(replay);

        Assert.Equal(3, frames.Count);
        Assert.True(watch.Elapsed < TimeSpan.FromSeconds(5), $"took {watch.Elapsed}");
        Assert.Equal(T0.AddHours(1).AddSeconds(1), frames[^1].RecordedAtUtc);
    }

    [Fact]
    public async Task Pause_holds_the_position_and_resume_carries_on()
    {
        await using var rig = await FlightRig.CreateAsync();
        var id = await rig.SeedSessionAsync(Enumerable.Range(0, 20).Select(i => Sample(T0.AddMilliseconds(50 * i))));
        await using var replay = await rig.Replay.OpenAsync(id, Ct);
        var run = replay.RunAsync(Ct);

        Assert.True(await replay.Frames.WaitToReadAsync());
        replay.Pause();
        Assert.Equal(ReplayState.Paused, replay.State);
        await Task.Delay(100);
        var held = replay.Published;
        await Task.Delay(300);
        Assert.Equal(held, replay.Published);
        Assert.True(held < 20);

        replay.Resume();
        replay.Speed = SessionReplay.MaxSpeed;
        var frames = new List<ReplayFrame>();
        await foreach (var frame in replay.Frames.ReadAllAsync())
        {
            frames.Add(frame);
        }

        await run;
        Assert.Equal(20, frames.Count);
        Assert.Equal(Enumerable.Range(0, 20).Select(i => (long)i), frames.Select(f => f.Index));
    }

    [Theory]
    [InlineData(0)]
    [InlineData(0.05)]
    [InlineData(65)]
    [InlineData(double.NaN)]
    public async Task Speed_outside_the_supported_range_is_refused(double speed)
    {
        await using var rig = await FlightRig.CreateAsync();
        var id = await rig.SeedSessionAsync([Sample(T0)]);
        await using var replay = await rig.Replay.OpenAsync(id, Ct);
        Assert.Throws<ArgumentOutOfRangeException>(() => replay.Speed = speed);
    }

    [Fact]
    public async Task Replay_freshness_is_measured_in_recorded_time()
    {
        await using var rig = await FlightRig.CreateAsync();
        var id = await rig.SeedSessionAsync([Sample(T0)]);
        await using var replay = await rig.Replay.OpenAsync(id, Ct);
        await PlayAsync(replay);

        // The recording is days old in wall time, but on the replay clock the last sample is current.
        var snapshot = replay.Telemetry.Snapshot();
        Assert.Equal(TelemetryHealth.Fresh, snapshot.Health);
        Assert.Equal(TelemetryValidity.Valid, snapshot[TelemetryField.BatteryRemaining].Validity);
        Assert.Equal(80, snapshot[TelemetryField.BatteryRemaining].Value);
    }

    [Fact]
    public async Task Opening_a_replay_needs_view_permission_and_is_audited()
    {
        await using var rig = await FlightRig.CreateAsync();
        var id = await rig.SeedSessionAsync([Sample(T0)]);
        var (_, viewer) = await rig.Harness.CreateReadyUserAsync("viewer", UserRole.Viewer, "viewer passphrase 1");
        var viewerReplay = new SessionReplayService(rig.Harness.Db.UnitOfWork, viewer.Authorization, Microsoft.Extensions.Options.Options.Create(rig.Settings), TimeProvider.System);
        await using (await viewerReplay.OpenAsync(id, Ct))
        {
        }

        await rig.Harness.Desk.Authentication.SignOutAsync(Ct);
        await Assert.ThrowsAsync<AuthorizationDeniedException>(() => rig.Replay.OpenAsync(id, Ct));

        await rig.Harness.SignInAdminAsync();
        var events = await rig.Harness.Desk.Audit.SearchAsync(new AuditQuery(T0.AddYears(-1), DateTimeOffset.UtcNow.AddYears(1)) { EventTypePrefix = FlightEventTypes.ReplayOpened }, PageRequest.First(), Ct);
        Assert.Single(events);
    }
}

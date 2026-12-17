using System.Diagnostics;
using System.Globalization;
using TrigunAeroOS.Application.Abstractions.Telemetry;
using TrigunAeroOS.Application.FlightLogs;
using TrigunAeroOS.Application.Replay;
using TrigunAeroOS.Domain.Connections;
using TrigunAeroOS.Domain.FlightSessions;
using TrigunAeroOS.Infrastructure.Telemetry.Transports;
using TrigunAeroOS.Infrastructure.Tests.FlightLogs;
using TrigunAeroOS.Infrastructure.Tests.Performance;
using Xunit.Abstractions;
using static TrigunAeroOS.Infrastructure.Tests.FlightLogs.FlightRig;

namespace TrigunAeroOS.Infrastructure.Tests.Robustness;

/// <summary>
/// Phase 7 simulator runs: the whole receive, display and record path running for a sustained
/// period at ten times the production telemetry rate, then the recording replayed. Nothing may
/// be lost, leak or slow down. The length comes from TRIGUN_SOAK_SECONDS (CI default 15 s;
/// the test report records a longer run).
/// </summary>
[Collection(RunAlone.Name)]
public sealed class SimulatorSoakTests(ITestOutputHelper output)
{
    private static readonly TimeSpan Duration = TimeSpan.FromSeconds(
        int.TryParse(Environment.GetEnvironmentVariable("TRIGUN_SOAK_SECONDS"), NumberStyles.Integer, CultureInfo.InvariantCulture, out var s) && s > 0 ? s : 15);

    [Fact]
    [Trait("Category", "Soak")]
    public async Task Sustained_telemetry_is_recorded_completely_and_replays_in_order()
    {
        // 10 ms bursts: ten times the simulator's production rate of one burst every 100 ms.
        await using var rig = await FlightRig.CreateAsync(simulator: new SimulatorOptions { TickInterval = TimeSpan.FromMilliseconds(10) });

        // A second subscriber reads like the screen does, so recording and display compete.
        using var display = await rig.Telemetry.SubscribeAsync(Ct);
        long displayed = 0;
        using var stop = new CancellationTokenSource();
        var reader = Task.Run(async () =>
        {
            try
            {
                await foreach (var _ in display.Reader.ReadAllAsync(stop.Token))
                {
                    displayed++;
                }
            }
            catch (OperationCanceledException)
            {
                // End of the run.
            }
        });

        GC.Collect();
        GC.WaitForPendingFinalizers();
        var memoryBefore = GC.GetTotalMemory(forceFullCollection: true);
        var clock = Stopwatch.StartNew();

        Assert.Equal(ConnectionState.Connected, await rig.Telemetry.ConnectAsync(new TransportProfile(TransportKind.Simulator), Ct));
        var sessionId = await rig.Recorder.StartAsync(rig.VehicleId, FlightSessionSource.Simulator, Ct);

        var checkpoints = new List<long>();
        while (clock.Elapsed < Duration)
        {
            await Task.Delay(1000);
            checkpoints.Add(rig.Recorder.Status.RecordsWritten);
            Assert.NotEqual(RecorderState.Failed, rig.Recorder.Status.State);
        }

        var status = await rig.Recorder.StopAsync(Ct);
        await rig.Telemetry.DisconnectAsync(Ct);
        await stop.CancelAsync();
        await reader;

        GC.Collect();
        GC.WaitForPendingFinalizers();
        var memoryAfter = GC.GetTotalMemory(forceFullCollection: true);
        var counters = rig.Telemetry.Diagnostics.Read();
        var session = (await rig.History.GetAsync(sessionId, Ct))!;
        var rate = session.RecordCount / Duration.TotalSeconds;

        output.WriteLine($"Run {Duration.TotalSeconds:F0} s: {session.RecordCount} records ({rate:F0}/s), {displayed} displayed, " +
                         $"{status.Batches} batches, {status.BusyRetries} busy retries, {session.DroppedRecordCount} recorder drops, " +
                         $"{counters.SubscriberDrops} subscriber drops, memory {memoryBefore / 1024} KB -> {memoryAfter / 1024} KB");

        // Nothing lost anywhere along the path.
        Assert.Equal(FlightSessionStatus.Completed, session.Status);
        Assert.False(session.HasGaps);
        Assert.Equal(0, session.DroppedRecordCount);
        Assert.Equal(0, counters.SubscriberDrops);
        Assert.Equal(0, counters.DecodeProblems.Values.Sum());
        Assert.Equal(0, counters.InvalidFields);
        Assert.True(rate > 100, $"Only {rate:F0} records per second were recorded.");
        // The display reader also sees samples from just before recording starts and after it stops.
        Assert.True(displayed >= session.RecordCount, $"{displayed} displayed, {session.RecordCount} recorded.");

        // Steady progress: the writer never stalled for a whole second after the first one.
        Assert.All(checkpoints.Skip(1).Zip(checkpoints.Skip(2)), pair => Assert.True(pair.Second > pair.First, "Recording stalled."));

        // No leak that grows with the length of the run (the records live in SQLite, not in memory).
        Assert.True(memoryAfter - memoryBefore < 32L * 1024 * 1024, $"Managed memory grew by {(memoryAfter - memoryBefore) / 1024} KB.");

        // The recording replays completely, in order, as replay frames.
        await using var replay = await rig.Replay.OpenAsync(sessionId, Ct);
        replay.Speed = SessionReplay.MaxSpeed;
        var run = replay.RunAsync(Ct);
        long played = 0;
        DateTimeOffset? last = null;
        await foreach (var frame in replay.Frames.ReadAllAsync())
        {
            Assert.True(frame.IsReplay);
            var at = frame.Sample.SourceTimestampUtc ?? frame.Sample.ReceivedAtUtc;
            Assert.True(last is null || at >= last, "Replay went backwards in time.");
            last = at;
            played++;
        }

        await run;
        Assert.Equal(session.RecordCount, played);
    }

    [Fact]
    [Trait("Category", "Soak")]
    public async Task Sustained_bad_input_is_counted_and_never_stops_recording()
    {
        await using var rig = await FlightRig.CreateAsync(simulator: new SimulatorOptions { TickInterval = TimeSpan.FromMilliseconds(10), InjectFaults = true });
        await rig.Telemetry.ConnectAsync(new TransportProfile(TransportKind.Simulator), Ct);
        var sessionId = await rig.Recorder.StartAsync(rig.VehicleId, FlightSessionSource.Simulator, Ct);

        await Task.Delay(Duration / 3);

        await rig.Recorder.StopAsync(Ct);
        Assert.NotEqual(ConnectionState.Faulted, rig.Telemetry.State);
        await rig.Telemetry.DisconnectAsync(Ct);

        var counters = rig.Telemetry.Diagnostics.Read();
        var session = (await rig.History.GetAsync(sessionId, Ct))!;
        output.WriteLine($"{session.RecordCount} records, {counters.DecodeProblems.Values.Sum()} decode problems, {counters.InvalidFields} invalid fields");

        Assert.Equal(FlightSessionStatus.Completed, session.Status);
        Assert.Equal(0, session.DroppedRecordCount);
        Assert.True(counters.DecodeProblems.Values.Sum() > 0);
        Assert.True(session.RecordCount > 0);
    }
}

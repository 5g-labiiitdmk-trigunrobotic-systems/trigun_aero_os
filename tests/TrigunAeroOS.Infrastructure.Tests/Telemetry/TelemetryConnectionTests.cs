using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using TrigunAeroOS.Application.Abstractions.Telemetry;
using TrigunAeroOS.Application.Security;
using TrigunAeroOS.Application.Settings;
using TrigunAeroOS.Application.Telemetry;
using TrigunAeroOS.Domain.Connections;
using TrigunAeroOS.Domain.Security;
using TrigunAeroOS.Domain.Telemetry;
using TrigunAeroOS.Domain.Users;
using TrigunAeroOS.Infrastructure.Telemetry;
using TrigunAeroOS.Infrastructure.Telemetry.Transports;
using TrigunAeroOS.Infrastructure.Telemetry.TrigunSim;
using TrigunAeroOS.Infrastructure.Tests.Security;

namespace TrigunAeroOS.Infrastructure.Tests.Telemetry;

/// <summary>
/// Blueprint 13.3 "Communication and telemetry" scenarios, end to end through the real pipeline
/// with the simulator and replay sources. No hardware is involved.
/// </summary>
public sealed class TelemetryConnectionTests
{
    private static readonly CancellationToken Ct = CancellationToken.None;
    private static readonly TimeSpan Wait = TimeSpan.FromSeconds(20);

    [Fact]
    public async Task Simulator_connects_and_produces_fresh_valid_telemetry()
    {
        await using var t = await Rig.CreateAsync(new SimulatorOptions { TickInterval = TimeSpan.FromMilliseconds(5) });
        Assert.Equal(ConnectionState.Connected, await t.Manager.ConnectAsync(new TransportProfile(TransportKind.Simulator), Ct));

        await Until(() => t.Manager.Snapshot().Health == TelemetryHealth.Fresh && t.Manager.Snapshot()[TelemetryField.BatteryRemaining].Validity == TelemetryValidity.Valid);
        var snapshot = t.Manager.Snapshot();
        Assert.Equal(TelemetryValidity.Valid, snapshot[TelemetryField.Position].Validity);
        Assert.InRange(snapshot[TelemetryField.Position].Position!.Value.Latitude, 9.99, 10.01);
        Assert.Equal(TelemetryValidity.Valid, snapshot[TelemetryField.Heading].Validity);
        Assert.Equal("trigun-sim/1", snapshot[TelemetryField.Heading].ProtocolId);
        Assert.Equal(0, t.Manager.Diagnostics.Read().DecodeProblems.Values.Sum());

        await t.Manager.DisconnectAsync(Ct);
        Assert.Equal(ConnectionState.Disconnected, t.Manager.State);
        Assert.Equal(TelemetryValidity.Unknown, t.Manager.Snapshot()[TelemetryField.Position].Validity);
    }

    [Fact]
    public async Task Telemetry_goes_stale_when_data_stops_and_is_never_shown_as_current()
    {
        await using var t = await Rig.CreateAsync(new SimulatorOptions { TickInterval = TimeSpan.Zero, SilentAfterTicks = 3 }, s => s.StaleAfterMilliseconds = 150);
        await t.Manager.ConnectAsync(new TransportProfile(TransportKind.Simulator), Ct);
        await Until(() => t.Manager.Snapshot()[TelemetryField.Position].Validity == TelemetryValidity.Valid);
        await Until(() => t.Manager.Snapshot()[TelemetryField.Position].Validity == TelemetryValidity.Stale);
        Assert.Equal(TelemetryHealth.Stale, t.Manager.Snapshot().Health);
    }

    [Fact]
    public async Task Fault_injection_counts_every_kind_of_bad_input_and_keeps_going()
    {
        await using var t = await Rig.CreateAsync(new SimulatorOptions { TickInterval = TimeSpan.Zero, InjectFaults = true, MaxTicks = 40 });
        await t.Manager.ConnectAsync(new TransportProfile(TransportKind.Simulator), Ct);
        await Until(() => t.Manager.State == ConnectionState.Disconnected);

        var c = t.Manager.Diagnostics.Read();
        Assert.True(c.DecodeProblems[DecodeProblem.SkippedBytes] > 0, "line noise");
        Assert.True(c.DecodeProblems[DecodeProblem.Oversized] > 0, "oversized message");
        Assert.True(c.DecodeProblems[DecodeProblem.BadChecksum] > 0, "malformed frame");
        Assert.True(c.DecodeProblems[DecodeProblem.UnsupportedMessage] > 0, "unsupported message type");
        Assert.True(c.DecodeProblems[DecodeProblem.Malformed] > 0, "payload too short");
        Assert.True(c.InvalidFields > 0, "out-of-range heading");
        Assert.True(c.StaleTimestamps > 0, "stale timestamp");
        Assert.True(c.SequenceGaps >= 3, "lost frames");
        Assert.True(c.Samples > 40 * 4, "good frames still decoded");
    }

    [Fact]
    public async Task Out_of_range_value_marks_only_that_field_invalid()
    {
        await using var t = await Rig.CreateAsync(new SimulatorOptions { TickInterval = TimeSpan.Zero, InjectFaults = true, MaxTicks = 6 });
        await t.Manager.ConnectAsync(new TransportProfile(TransportKind.Simulator), Ct);
        await Until(() => t.Manager.State == ConnectionState.Disconnected);

        // The stream ended, which resets state; check the counters instead, then re-run to the faulty frame and inspect.
        Assert.True(t.Manager.Diagnostics.Read().InvalidFields >= 1);

        var state = new TelemetryState(TimeProvider.System, _ => TimeSpan.FromMinutes(1));
        var sample = new TelemetrySample { ProtocolId = "test", ReceivedAtUtc = DateTimeOffset.UtcNow, HeadingDegrees = 650, RollDegrees = 3 };
        state.Apply(sample, TelemetrySampleValidator.Check(sample, TimeSpan.FromSeconds(1), TimeSpan.FromSeconds(1)));
        var snapshot = state.Snapshot();
        Assert.Equal(TelemetryValidity.Invalid, snapshot[TelemetryField.Heading].Validity);
        Assert.Null(snapshot[TelemetryField.Heading].Value);
        Assert.Equal(TelemetryValidity.Valid, snapshot[TelemetryField.Roll].Validity);
        Assert.Equal(TelemetryValidity.Unknown, snapshot[TelemetryField.Pitch].Validity);
    }

    [Fact]
    public async Task Unavailable_port_is_retried_with_backoff_then_connects()
    {
        await using var t = await Rig.CreateAsync(new SimulatorOptions { TickInterval = TimeSpan.FromMilliseconds(5), FailOpens = 2 });
        var states = new List<ConnectionState>();
        t.Manager.StateChanged += (_, s) => { lock (states) { states.Add(s); } };

        Assert.Equal(ConnectionState.Connected, await t.Manager.ConnectAsync(new TransportProfile(TransportKind.Simulator), Ct));
        Assert.Equal(2, t.Manager.Diagnostics.Read().Reconnects);
        Assert.Equal(ConnectionState.Connected, states[^1]);
    }

    [Fact]
    public async Task Port_that_never_opens_ends_Faulted_after_bounded_retries()
    {
        await using var t = await Rig.CreateAsync(new SimulatorOptions { FailOpens = 100 }, s => s.MaxReconnectAttempts = 3);
        Assert.Equal(ConnectionState.Faulted, await t.Manager.ConnectAsync(new TransportProfile(TransportKind.Simulator), Ct));
        Assert.Equal(3, t.Manager.Diagnostics.Read().Reconnects);
        Assert.NotNull(t.Manager.LastError);
        Assert.Equal(TelemetryHealth.NoData, t.Manager.Snapshot().Health);

        // A faulted source can be tried again by a person.
        await t.Manager.DisconnectAsync(Ct);
        Assert.Equal(ConnectionState.Disconnected, t.Manager.State);
    }

    [Fact]
    public async Task Device_disconnect_triggers_reconnection_and_clears_old_data()
    {
        await using var t = await Rig.CreateAsync(new SimulatorOptions { TickInterval = TimeSpan.FromMilliseconds(5), DisconnectAfterTicks = 5 }, s => s.MaxReconnectAttempts = 2);
        var sawReconnect = new TaskCompletionSource();
        t.Manager.StateChanged += (_, s) =>
        {
            if (s == ConnectionState.Connecting)
            {
                sawReconnect.TrySetResult();
            }
        };

        await t.Manager.ConnectAsync(new TransportProfile(TransportKind.Simulator), Ct);
        await sawReconnect.Task.WaitAsync(Wait);
        await Until(() => t.Manager.Diagnostics.Read().Reconnects >= 2);
        await t.Manager.DisconnectAsync(Ct);
        Assert.Equal(ConnectionState.Disconnected, t.Manager.State);
    }

    [Fact]
    public async Task Silence_marks_the_link_Degraded_then_lost()
    {
        await using var t = await Rig.CreateAsync(
            new SimulatorOptions { TickInterval = TimeSpan.Zero, SilentAfterTicks = 2 },
            s => { s.ReadTimeoutMilliseconds = 100; s.MaxReconnectAttempts = 0; });
        var degraded = new TaskCompletionSource();
        t.Manager.StateChanged += (_, s) =>
        {
            if (s == ConnectionState.Degraded)
            {
                degraded.TrySetResult();
            }
        };

        await t.Manager.ConnectAsync(new TransportProfile(TransportKind.Simulator), Ct);
        await degraded.Task.WaitAsync(Wait);
        await Until(() => t.Manager.State == ConnectionState.Faulted);
        Assert.True(t.Manager.Diagnostics.Read().ReadTimeouts >= 3);
    }

    [Fact]
    public async Task Slow_subscriber_loses_oldest_samples_and_the_loss_is_counted()
    {
        await using var t = await Rig.CreateAsync(new SimulatorOptions { TickInterval = TimeSpan.Zero, MaxTicks = 100 }, s => s.SubscriberQueueCapacity = 16);
        using var subscription = await t.Manager.SubscribeAsync(Ct);
        await t.Manager.ConnectAsync(new TransportProfile(TransportKind.Simulator), Ct);
        await Until(() => t.Manager.State == ConnectionState.Disconnected);

        Assert.Equal(16, subscription.Reader.Count);
        Assert.True(t.Manager.Diagnostics.Read().SubscriberDrops >= 100 * 4 - 16);
    }

    [Fact]
    public async Task Replay_plays_a_recorded_file_and_ends_cleanly()
    {
        await using var t = await Rig.CreateAsync(new SimulatorOptions());
        var frames = Enumerable.Range(0, 50)
            .SelectMany(i => TrigunSimProtocol.Frame(TrigunSimProtocol.Position, (ushort)i, TrigunSimProtocol.PositionPayload(1, 1_000_000 + i, 100_000_000, 200_000_000, 1000, 500)))
            .ToArray();
        await File.WriteAllBytesAsync(Path.Combine(t.Harness.Db.Paths.Flights, "sortie.tsim"), frames);
        using var subscription = await t.Manager.SubscribeAsync(Ct);

        await t.Manager.ConnectAsync(new TransportProfile(TransportKind.Replay, ReplayFileName: "sortie.tsim"), Ct);
        await Until(() => t.Manager.State == ConnectionState.Disconnected);

        // Historical sender times are kept on the samples but do not make them "stale timestamps".
        Assert.Equal(50, subscription.Reader.Count);
        Assert.Equal(0, t.Manager.Diagnostics.Read().StaleTimestamps);
    }

    [Theory]
    [InlineData(11)]
    [InlineData(12)]
    [InlineData(13)]
    public async Task A_damaged_replay_file_plays_what_is_intact_and_counts_the_rest(int seed)
    {
        // Phase 7: damaged protocol input end to end, through the real reader and pipeline.
        await using var t = await Rig.CreateAsync(new SimulatorOptions());
        var frames = Enumerable.Range(0, 200)
            .SelectMany(i => TrigunSimProtocol.Frame(TrigunSimProtocol.Position, (ushort)i, TrigunSimProtocol.PositionPayload(1, 1_000_000 + i, 100_000_000, 200_000_000, 1000, 500)))
            .ToArray();
        var random = new Random(seed);
        for (var i = 0; i < 40; i++)
        {
            frames[random.Next(frames.Length)] = (byte)random.Next(256);
        }

        await File.WriteAllBytesAsync(Path.Combine(t.Harness.Db.Paths.Flights, "damaged.tsim"), frames);
        using var subscription = await t.Manager.SubscribeAsync(Ct);

        await t.Manager.ConnectAsync(new TransportProfile(TransportKind.Replay, ReplayFileName: "damaged.tsim"), Ct);
        await Until(() => t.Manager.State == ConnectionState.Disconnected);

        var counters = t.Manager.Diagnostics.Read();
        Assert.InRange(subscription.Reader.Count, 150, 199);
        Assert.True(counters.DecodeProblems.Values.Sum() > 0);
        Assert.Equal(frames.Length, counters.Bytes);
        while (subscription.Reader.TryRead(out var sample))
        {
            Assert.InRange(sample.Latitude ?? 0, -90, 90);
        }
    }

    [Theory]
    [InlineData("../outside.tsim")]
    [InlineData("C:\\Windows\\evil.tsim")]
    [InlineData("/etc/passwd")]
    [InlineData("not-a-replay.txt")]
    [InlineData("missing.tsim")]
    public async Task Replay_only_reads_named_files_inside_the_Flights_folder(string name)
    {
        await using var t = await Rig.CreateAsync(new SimulatorOptions());
        Assert.Equal(ConnectionState.Faulted, await t.Manager.ConnectAsync(new TransportProfile(TransportKind.Replay, ReplayFileName: name), Ct));
        Assert.Equal(0, t.Manager.Diagnostics.Read().Reconnects);
    }

    [Fact]
    public async Task Transport_not_enabled_in_settings_is_refused()
    {
        await using var t = await Rig.CreateAsync(new SimulatorOptions(), s => s.AllowedTransports = ["Replay"]);
        var denied = await Assert.ThrowsAsync<AuthorizationDeniedException>(() => t.Manager.ConnectAsync(new TransportProfile(TransportKind.Simulator), Ct));
        Assert.Equal(DenialReason.RuleViolation, denied.Reason);
    }

    [Theory]
    [InlineData(UserRole.Viewer)]
    [InlineData(UserRole.Planner)]
    public async Task Only_operators_and_administrators_may_open_a_source(UserRole role)
    {
        await using var t = await Rig.CreateAsync(new SimulatorOptions());
        var (_, desk) = await t.Harness.CreateReadyUserAsync("person", role, "person passphrase 1");
        var manager = t.NewManager(desk);
        var denied = await Assert.ThrowsAsync<AuthorizationDeniedException>(() => manager.ConnectAsync(new TransportProfile(TransportKind.Simulator), Ct));
        Assert.Equal(Permission.ConnectTelemetrySources, denied.Permission);
    }

    [Fact]
    public async Task A_transport_that_throws_unexpectedly_faults_instead_of_looking_alive()
    {
        await using var t = await Rig.CreateAsync(new SimulatorOptions());
        await using var manager = new TelemetryConnectionManager(
            new ThrowingFactory(), t.Harness.Desk.Authorization, t.Harness.Db.UnitOfWork, Options.Create(new AppSettings()), TimeProvider.System, NullLogger<TelemetryConnectionManager>.Instance);

        await manager.ConnectAsync(new TransportProfile(TransportKind.Simulator), Ct);
        await Until(() => manager.State == ConnectionState.Faulted);
        Assert.Contains("unexpectedly", manager.LastError, StringComparison.Ordinal);
        Assert.Equal(TelemetryHealth.NoData, manager.Snapshot().Health);
    }

    [Fact]
    public void Reconnect_delays_grow_exponentially_and_are_capped()
    {
        var policy = new ReconnectPolicy(10, TimeSpan.FromMilliseconds(500), TimeSpan.FromSeconds(30));
        Assert.Equal(500, policy.DelayFor(1, 0.9999999).TotalMilliseconds, 0);
        Assert.Equal(4000, policy.DelayFor(4, 0.9999999).TotalMilliseconds, 0);
        Assert.Equal(30000, policy.DelayFor(20, 0.9999999).TotalMilliseconds, 0);
        Assert.Equal(TimeSpan.Zero, policy.DelayFor(5, 0));
    }

    [Fact]
    public void Connection_state_machine_refuses_undefined_transitions()
    {
        Assert.True(ConnectionTransitions.IsAllowed(ConnectionState.Connected, ConnectionState.Degraded));
        Assert.False(ConnectionTransitions.IsAllowed(ConnectionState.Disconnected, ConnectionState.Connected));
        Assert.False(ConnectionTransitions.IsAllowed(ConnectionState.Faulted, ConnectionState.Connected));
        Assert.Throws<Domain.Common.DomainValidationException>(() => ConnectionTransitions.Ensure(ConnectionState.Disconnected, ConnectionState.Degraded));
    }

    private static async Task Until(Func<bool> condition)
    {
        var deadline = DateTime.UtcNow + Wait;
        while (!condition())
        {
            if (DateTime.UtcNow > deadline)
            {
                Assert.Fail("Condition not reached in time.");
            }

            await Task.Delay(10);
        }
    }

    private sealed class Rig : IAsyncDisposable
    {
        private readonly SimulatorOptions _simulator;
        private readonly AppSettings _settings;

        private Rig(SecurityHarness harness, SimulatorOptions simulator, AppSettings settings)
        {
            Harness = harness;
            _simulator = simulator;
            _settings = settings;
            Manager = NewManager(harness.Desk);
        }

        public SecurityHarness Harness { get; }

        public TelemetryConnectionManager Manager { get; }

        public static async Task<Rig> CreateAsync(SimulatorOptions simulator, Action<TelemetrySettings>? configure = null)
        {
            var harness = await SecurityHarness.CreateAsync();
            await harness.SignInAdminAsync();
            var settings = new AppSettings();
            configure?.Invoke(settings.Telemetry);
            return new Rig(harness, simulator, settings);
        }

        public TelemetryConnectionManager NewManager(Desk desk)
        {
            var factory = new TelemetryChannelFactory(Harness.Db.Paths, Options.Create(_settings), TimeProvider.System, new TrigunAeroOS.Infrastructure.Simulation.SimulatedVehicle())
            {
                SimulatorOptionsOverride = _ => _simulator,
                ReplayChunkDelay = TimeSpan.Zero,
            };
            Directory.CreateDirectory(Harness.Db.Paths.Flights);
            return new TelemetryConnectionManager(factory, desk.Authorization, Harness.Db.UnitOfWork, Options.Create(_settings), TimeProvider.System, NullLogger<TelemetryConnectionManager>.Instance)
            {
                ReconnectPolicy = new ReconnectPolicy(_settings.Telemetry.MaxReconnectAttempts, TimeSpan.FromMilliseconds(10), TimeSpan.FromMilliseconds(50)),
            };
        }

        public async ValueTask DisposeAsync()
        {
            await Manager.DisposeAsync();
            await Harness.DisposeAsync();
        }
    }

    private sealed class ThrowingFactory : ITelemetryChannelFactory
    {
        public TelemetryChannel Create(TransportProfile profile) => new(new ThrowingTransport(), new TrigunSimDecoder());
    }

    private sealed class ThrowingTransport : ITelemetryTransport
    {
        public string Description => "throwing test transport";

        public Task OpenAsync(CancellationToken cancellationToken) => Task.CompletedTask;

        public ValueTask<int> ReadAsync(Memory<byte> buffer, CancellationToken cancellationToken) =>
            throw new NotSupportedException("bug in transport");

        public ValueTask DisposeAsync() => ValueTask.CompletedTask;
    }
}

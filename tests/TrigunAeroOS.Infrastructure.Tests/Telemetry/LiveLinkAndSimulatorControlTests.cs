using System.Net;
using System.Net.Sockets;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using TrigunAeroOS.Application.Abstractions.Input;
using TrigunAeroOS.Application.Abstractions.Simulation;
using TrigunAeroOS.Application.Abstractions.Telemetry;
using TrigunAeroOS.Application.Security;
using TrigunAeroOS.Application.Settings;
using TrigunAeroOS.Application.Simulation;
using TrigunAeroOS.Application.Telemetry;
using TrigunAeroOS.Domain.Connections;
using TrigunAeroOS.Domain.Telemetry;
using TrigunAeroOS.Domain.Users;
using TrigunAeroOS.Infrastructure.Input;
using TrigunAeroOS.Infrastructure.Simulation;
using TrigunAeroOS.Infrastructure.Telemetry;
using TrigunAeroOS.Infrastructure.Tests.Security;

namespace TrigunAeroOS.Infrastructure.Tests.Telemetry;

/// <summary>
/// ADR-0017 end to end: MAVLink over UDP through the real pipeline, and the flight controls
/// acting on the controllable simulator only.
/// </summary>
public sealed class LiveLinkAndSimulatorControlTests
{
    private static readonly CancellationToken Ct = CancellationToken.None;
    private static readonly TimeSpan Wait = TimeSpan.FromSeconds(20);

    // pymavlink frames, see MavlinkDecoderTests.
    private const string HeartbeatV2 = "FD09000000010100000004000000020381030306DA";
    private const string GlobalPositionV2 = "FD1C0000000101210000E803000015CD5B07ECF3C5E4F049020050C300002C0170FE0A0028231C5B";
    private const string SysStatusV2 = "FD1F0000000101010000000000000000000000000000F401B83DFFFF0000000000000000000000004C6F40";

    [Fact]
    public async Task MAVLink_over_UDP_reaches_the_live_picture()
    {
        await using var rig = await Rig.CreateAsync();
        var port = FreeUdpPort();
        rig.Settings.Telemetry.UdpBindAddress = "127.0.0.1";

        Assert.Equal(ConnectionState.Connected, await rig.Manager.ConnectAsync(new TransportProfile(TransportKind.Udp, UdpPort: port), Ct));
        using var sender = new UdpClient();
        var target = new IPEndPoint(IPAddress.Loopback, port);
        var frames = Convert.FromHexString(HeartbeatV2 + GlobalPositionV2 + SysStatusV2);

        await Until(async () =>
        {
            await sender.SendAsync(frames, target);
            return rig.Manager.Snapshot()[TelemetryField.Position].Validity == TelemetryValidity.Valid
                && rig.Manager.Snapshot()[TelemetryField.BatteryVoltage].Validity == TelemetryValidity.Valid;
        });

        var snapshot = rig.Manager.Snapshot();
        Assert.Equal(12.3456789, snapshot[TelemetryField.Position].Position!.Value.Latitude, 6);
        Assert.Equal("mavlink/2", snapshot[TelemetryField.Position].ProtocolId);
        Assert.Equal("MAVLink system 1", rig.Manager.CurrentSourceId);
        Assert.Equal(TransportKind.Udp, rig.Manager.CurrentProfile?.Kind);

        // A MAVLink link never makes the flight controls available.
        Assert.False(rig.Control.IsAvailable);
        var refused = await rig.Control.ExecuteAsync(SimulatorCommand.Arm, Ct);
        Assert.False(refused.Accepted);
        Assert.Equal(SimulatedFlightMode.Disarmed, rig.Vehicle.Status.Mode);

        await rig.Manager.DisconnectAsync(Ct);
        Assert.Null(rig.Manager.CurrentProfile);
    }

    [Fact]
    public async Task UDP_port_in_use_is_reported_in_plain_words()
    {
        await using var rig = await Rig.CreateAsync();
        rig.Settings.Telemetry.UdpBindAddress = "127.0.0.1";
        using var blocker = new UdpClient(new IPEndPoint(IPAddress.Loopback, 0));
        var port = ((IPEndPoint)blocker.Client.LocalEndPoint!).Port;

        var state = await rig.Manager.ConnectAsync(new TransportProfile(TransportKind.Udp, UdpPort: port), Ct);

        Assert.NotEqual(ConnectionState.Connected, state);
        await Until(() => Task.FromResult(rig.Manager.LastError is not null));
        Assert.Contains($"UDP port {port}", rig.Manager.LastError, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData("COM0", 57_600)]
    [InlineData("COM3; del", 57_600)]
    [InlineData("..\\COM3", 57_600)]
    [InlineData("COM3", 12_345)]
    [InlineData("", 57_600)]
    public async Task Bad_serial_settings_are_refused_before_anything_is_opened(string port, int baud)
    {
        await using var rig = await Rig.CreateAsync();

        var state = await rig.Manager.ConnectAsync(new TransportProfile(TransportKind.Serial, SerialPort: port, BaudRate: baud), Ct);

        Assert.Equal(ConnectionState.Faulted, state);
        Assert.NotNull(rig.Manager.LastError);
    }

    [Theory]
    [InlineData(0)]
    [InlineData(80)]
    [InlineData(70_000)]
    public async Task Bad_UDP_ports_are_refused(int port)
    {
        await using var rig = await Rig.CreateAsync();

        Assert.Equal(ConnectionState.Faulted, await rig.Manager.ConnectAsync(new TransportProfile(TransportKind.Udp, UdpPort: port), Ct));
    }

    [Fact]
    public async Task Flight_buttons_fly_the_controllable_simulator_through_a_whole_flight()
    {
        await using var rig = await Rig.CreateAsync();
        await rig.Manager.ConnectAsync(new TransportProfile(TransportKind.Simulator, SimulatorScenarios.Controllable), Ct);
        Assert.True(rig.Control.IsAvailable);

        Assert.False((await rig.Control.ExecuteAsync(SimulatorCommand.Takeoff, Ct)).Accepted); // not armed yet
        Assert.True((await rig.Control.ExecuteAsync(SimulatorCommand.Arm, Ct)).Accepted);
        Assert.True((await rig.Control.ExecuteAsync(SimulatorCommand.Takeoff, Ct)).Accepted);
        await Until(() => Task.FromResult(rig.Vehicle.Status.Mode == SimulatedFlightMode.Hold));
        await Until(() => Task.FromResult(rig.Manager.Snapshot()[TelemetryField.AltitudeRelative].Value is >= 9.5));
        Assert.False((await rig.Control.ExecuteAsync(SimulatorCommand.Disarm, Ct)).Accepted); // in the air

        rig.Control.SetSticks(new StickInput(1, 0, 0, 0));
        Assert.Equal(SimulatedFlightMode.Manual, rig.Vehicle.Status.Mode);
        await Until(() => Task.FromResult(rig.Manager.Snapshot()[TelemetryField.GroundSpeed].Value is > 3));
        rig.Control.SetSticks(StickInput.Centred);

        Assert.True((await rig.Control.ExecuteAsync(SimulatorCommand.ReturnToLaunch, Ct)).Accepted);
        await Until(() => Task.FromResult(rig.Vehicle.Status.Mode is SimulatedFlightMode.ArmedOnGround or SimulatedFlightMode.Disarmed));
        var home = rig.Manager.Snapshot()[TelemetryField.Position].Position!.Value;
        Assert.Equal(SimulatedVehicle.HomeLatitude, home.Latitude, 4);
        Assert.Equal(SimulatedVehicle.HomeLongitude, home.Longitude, 4);

        Assert.True((await rig.Control.ExecuteAsync(SimulatorCommand.Disarm, Ct)).Accepted);
        var query = new Application.Abstractions.Persistence.AuditQuery(DateTimeOffset.MinValue, DateTimeOffset.MaxValue) { EventTypePrefix = "simulator." };
        var audit = await rig.Harness.Desk.Audit.SearchAsync(query, Application.Abstractions.Persistence.PageRequest.First(), Ct);
        Assert.True(audit.Count >= 6);
    }

    [Fact]
    public async Task Viewers_cannot_fly_the_simulator()
    {
        await using var rig = await Rig.CreateAsync();
        await rig.Manager.ConnectAsync(new TransportProfile(TransportKind.Simulator, SimulatorScenarios.Controllable), Ct);
        var (_, viewer) = await rig.Harness.CreateReadyUserAsync("viewer1", UserRole.Viewer, "viewer password 123");
        var control = rig.NewControl(viewer);

        await Assert.ThrowsAsync<AuthorizationDeniedException>(() => control.ExecuteAsync(SimulatorCommand.Arm, Ct));
        control.SetSticks(new StickInput(1, 0, 0, 0));
        Assert.Equal(SimulatedFlightMode.Disarmed, rig.Vehicle.Status.Mode);
    }

    [Fact]
    public async Task Controls_are_unavailable_with_the_circling_simulator()
    {
        await using var rig = await Rig.CreateAsync();
        await rig.Manager.ConnectAsync(new TransportProfile(TransportKind.Simulator, SimulatorScenarios.SampleVehicle), Ct);

        Assert.False(rig.Control.IsAvailable);
        Assert.False((await rig.Control.ExecuteAsync(SimulatorCommand.Arm, Ct)).Accepted);
    }

    [Fact]
    public void Simulated_vehicle_obeys_the_ground_rules()
    {
        var v = new SimulatedVehicle();
        Assert.False(v.Execute(SimulatorCommand.Land).Accepted);
        Assert.False(v.Execute(SimulatorCommand.ReturnToLaunch).Accepted);
        Assert.False(v.Execute(SimulatorCommand.Abort).Accepted);
        Assert.True(v.Execute(SimulatorCommand.Arm).Accepted);
        Assert.False(v.Execute(SimulatorCommand.Arm).Accepted);
        Assert.True(v.Execute(SimulatorCommand.Takeoff).Accepted);
        Fly(v, seconds: 6);
        Assert.Equal(SimulatedFlightMode.Hold, v.Status.Mode);
        Assert.Equal(SimulatedVehicle.TakeoffAltitudeMeters, v.Status.AltitudeMeters, 3);

        // Abort stops at once and holds; it never cuts the motors.
        v.SetSticks(new StickInput(1, 0, 0, 0));
        Fly(v, seconds: 3);
        v.SetSticks(StickInput.Centred);
        Assert.True(v.Execute(SimulatorCommand.Abort).Accepted);
        var after = v.Advance(TimeSpan.FromMilliseconds(100));
        Assert.Equal(0, after.GroundSpeedMetersPerSecond, 3);
        Assert.Equal(SimulatedFlightMode.Hold, after.Mode);
        Assert.True(v.Status.IsArmed);

        Assert.True(v.Execute(SimulatorCommand.Land).Accepted);
        Fly(v, seconds: 10);
        Assert.Equal(SimulatedFlightMode.ArmedOnGround, v.Status.Mode);
        Fly(v, seconds: 16);
        Assert.Equal(SimulatedFlightMode.Disarmed, v.Status.Mode); // automatic disarm after landing
    }

    [Fact]
    public void Sticks_turn_and_climb_and_never_go_below_the_ground()
    {
        var v = new SimulatedVehicle();
        v.Execute(SimulatorCommand.Arm);
        v.Execute(SimulatorCommand.Takeoff);
        Fly(v, seconds: 5);

        v.SetSticks(new StickInput(0, 0, 0, 1));
        var turned = Fly(v, seconds: 1.5);
        Assert.InRange(turned.HeadingDegrees, 60, 90);

        v.SetSticks(new StickInput(0, 0, -1, 0));
        var down = Fly(v, seconds: 10);
        Assert.Equal(0, down.AltitudeRelativeMeters, 3);
        Assert.Equal(SimulatedFlightMode.ArmedOnGround, down.Mode);
    }

    private static SimulatedVehicleState Fly(SimulatedVehicle v, double seconds)
    {
        SimulatedVehicleState state = v.Advance(TimeSpan.Zero);
        for (var t = 0.0; t < seconds; t += 0.1)
        {
            state = v.Advance(TimeSpan.FromMilliseconds(100));
        }

        return state;
    }

    [Fact]
    public async Task Gamepad_flies_the_controllable_simulator_one_press_at_a_time()
    {
        await using var rig = await Rig.CreateAsync();
        var pad = new FakeGamepad();
        var gamepad = new GamepadSimulatorControl(pad, rig.Control);
        await rig.Manager.ConnectAsync(new TransportProfile(TransportKind.Simulator, SimulatorScenarios.Controllable), Ct);

        pad.State = new GamepadSnapshot(GamepadButtons.Start, 0, 0, 0, 0);
        Assert.True((await gamepad.PollAsync(Ct))?.Accepted);
        Assert.True(gamepad.IsConnected);
        Assert.Null(await gamepad.PollAsync(Ct)); // still held: no second command

        pad.State = new GamepadSnapshot(GamepadButtons.A, 0, 0, 0, 0);
        Assert.True((await gamepad.PollAsync(Ct))?.Accepted);
        await Until(() => Task.FromResult(rig.Vehicle.Status.Mode == SimulatedFlightMode.Hold));

        // Right stick forward: manual flight; letting go centres the sticks.
        pad.State = new GamepadSnapshot(GamepadButtons.None, 0, 0, 0, 1);
        await gamepad.PollAsync(Ct);
        Assert.Equal(SimulatedFlightMode.Manual, rig.Vehicle.Status.Mode);
        await Until(() => Task.FromResult(rig.Manager.Snapshot()[TelemetryField.GroundSpeed].Value is > 3));
        pad.State = new GamepadSnapshot(GamepadButtons.None, 0, 0, 0, 0);
        await gamepad.PollAsync(Ct);

        // Both shoulders: Abort (hold). One shoulder alone does nothing.
        pad.State = new GamepadSnapshot(GamepadButtons.LeftShoulder, 0, 0, 0, 0);
        Assert.Null(await gamepad.PollAsync(Ct));
        pad.State = new GamepadSnapshot(GamepadButtons.LeftShoulder | GamepadButtons.RightShoulder, 0, 0, 0, 0);
        var abort = await gamepad.PollAsync(Ct);
        Assert.True(abort?.Accepted);
        Assert.Equal(SimulatedFlightMode.Hold, rig.Vehicle.Status.Mode);

        // Unplugged: nothing happens and the status says so.
        pad.State = null;
        Assert.Null(await gamepad.PollAsync(Ct));
        Assert.False(gamepad.IsConnected);
    }

    [Fact]
    public async Task Gamepad_does_nothing_with_a_real_link_or_the_circling_simulator()
    {
        await using var rig = await Rig.CreateAsync();
        var pad = new FakeGamepad { State = new GamepadSnapshot(GamepadButtons.Start, 0, 1, 0, 1) };
        var gamepad = new GamepadSimulatorControl(pad, rig.Control);

        Assert.Null(await gamepad.PollAsync(Ct)); // not connected at all
        await rig.Manager.ConnectAsync(new TransportProfile(TransportKind.Simulator, SimulatorScenarios.SampleVehicle), Ct);
        Assert.Null(await gamepad.PollAsync(Ct));
        Assert.Equal(SimulatedFlightMode.Disarmed, rig.Vehicle.Status.Mode);
        await rig.Manager.DisconnectAsync(Ct);

        // Start held while the controllable simulator connects does not arm it; a fresh press does.
        await rig.Manager.ConnectAsync(new TransportProfile(TransportKind.Simulator, SimulatorScenarios.Controllable), Ct);
        pad.State = new GamepadSnapshot(GamepadButtons.Start, 0, 0, 0, 0);
        Assert.Null(await gamepad.PollAsync(Ct));
        pad.State = new GamepadSnapshot(GamepadButtons.None, 0, 0, 0, 0);
        await gamepad.PollAsync(Ct);
        pad.State = new GamepadSnapshot(GamepadButtons.Start, 0, 0, 0, 0);
        Assert.True((await gamepad.PollAsync(Ct))?.Accepted);
    }

    [Fact]
    public void XInput_state_maps_to_buttons_and_stick_fractions()
    {
        var state = new XInputGamepad.XInputGamepadState
        {
            Buttons = 0x1000 | 0x0100 | 0x0200 | 0x0010, // A, LB, RB, Start
            ThumbLX = short.MinValue,
            ThumbLY = short.MaxValue,
            ThumbRX = 0,
            ThumbRY = -16384,
        };

        var snapshot = XInputGamepad.Map(state);

        Assert.Equal(GamepadButtons.A | GamepadButtons.LeftShoulder | GamepadButtons.RightShoulder | GamepadButtons.Start, snapshot.Buttons);
        Assert.Equal(-1.0, snapshot.LeftX, 6);
        Assert.Equal(1.0, snapshot.LeftY, 6);
        Assert.Equal(0.0, snapshot.RightX, 6);
        Assert.Equal(-0.5, snapshot.RightY, 3);
    }

    [Fact]
    public void XInput_reader_returns_nothing_where_xinput_does_not_exist()
    {
        if (OperatingSystem.IsWindows())
        {
            return; // On Windows the answer depends on whether a controller is plugged in.
        }

        Assert.Null(new XInputGamepad().TryRead());
    }

    private static int FreeUdpPort()
    {
        using var probe = new UdpClient(new IPEndPoint(IPAddress.Loopback, 0));
        return ((IPEndPoint)probe.Client.LocalEndPoint!).Port;
    }

    private static async Task Until(Func<Task<bool>> condition)
    {
        var deadline = DateTime.UtcNow + Wait;
        while (!await condition())
        {
            Assert.True(DateTime.UtcNow < deadline, "Timed out waiting for the condition.");
            await Task.Delay(20);
        }
    }

    private sealed class Rig : IAsyncDisposable
    {
        private Rig(SecurityHarness harness, AppSettings settings)
        {
            Harness = harness;
            Settings = settings;
            Vehicle = new SimulatedVehicle();
            var factory = new TelemetryChannelFactory(harness.Db.Paths, Options.Create(settings), TimeProvider.System, Vehicle)
            {
                ControllableTickInterval = TimeSpan.FromMilliseconds(20),
            };
            Manager = new TelemetryConnectionManager(factory, harness.Desk.Authorization, harness.Db.UnitOfWork, Options.Create(settings), TimeProvider.System, NullLogger<TelemetryConnectionManager>.Instance)
            {
                ReconnectPolicy = new ReconnectPolicy(0, TimeSpan.FromMilliseconds(10), TimeSpan.FromMilliseconds(50)),
            };
            Control = NewControl(harness.Desk);
        }

        public SecurityHarness Harness { get; }

        public AppSettings Settings { get; }

        public SimulatedVehicle Vehicle { get; }

        public TelemetryConnectionManager Manager { get; }

        public SimulatorControlService Control { get; }

        public static async Task<Rig> CreateAsync()
        {
            var harness = await SecurityHarness.CreateAsync();
            await harness.SignInAdminAsync();
            return new Rig(harness, new AppSettings());
        }

        public SimulatorControlService NewControl(Desk desk) =>
            new(Vehicle, Manager, desk.Authorization, desk.Session, Harness.Db.UnitOfWork, TimeProvider.System, NullLogger<SimulatorControlService>.Instance);

        public async ValueTask DisposeAsync()
        {
            await Manager.DisposeAsync();
            await Harness.DisposeAsync();
        }
    }

    private sealed class FakeGamepad : IGamepad
    {
        public GamepadSnapshot? State { get; set; }

        public GamepadSnapshot? TryRead() => State;
    }
}

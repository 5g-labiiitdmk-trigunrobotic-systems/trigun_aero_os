using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using TrigunAeroOS.Application.Abstractions.Persistence;
using TrigunAeroOS.Application.Abstractions.Telemetry;
using TrigunAeroOS.Application.FlightLogs;
using TrigunAeroOS.Application.Replay;
using TrigunAeroOS.Application.Settings;
using TrigunAeroOS.Application.Telemetry;
using TrigunAeroOS.Application.Vehicles;
using TrigunAeroOS.Domain.Connections;
using TrigunAeroOS.Domain.FlightSessions;
using TrigunAeroOS.Domain.Telemetry;
using TrigunAeroOS.Infrastructure.FileStorage;
using TrigunAeroOS.Infrastructure.Telemetry;
using TrigunAeroOS.Infrastructure.Telemetry.Transports;
using TrigunAeroOS.Infrastructure.Tests.Persistence;
using TrigunAeroOS.Infrastructure.Tests.Security;

namespace TrigunAeroOS.Infrastructure.Tests.FlightLogs;

/// <summary>
/// The Phase 5 services over a real database, with the simulator as the telemetry source.
/// <see cref="Faults"/> wraps the unit of work so tests can make writes fail like a full disk or a
/// busy database.
/// </summary>
internal sealed class FlightRig : IAsyncDisposable
{
    public static readonly CancellationToken Ct = CancellationToken.None;

    private FlightRig(SecurityHarness harness, AppSettings settings, SimulatorOptions simulator)
    {
        Harness = harness;
        Settings = settings;
        Faults = new FaultyUnitOfWorkFactory(harness.Db.UnitOfWork);
        Directory.CreateDirectory(harness.Db.Paths.Flights);
        var factory = new TelemetryChannelFactory(harness.Db.Paths, Options.Create(settings), TimeProvider.System, new TrigunAeroOS.Infrastructure.Simulation.SimulatedVehicle()) { SimulatorOptionsOverride = _ => simulator };
        Telemetry = new TelemetryConnectionManager(factory, harness.Desk.Authorization, harness.Db.UnitOfWork, Options.Create(settings), TimeProvider.System, NullLogger<TelemetryConnectionManager>.Instance)
        {
            ReconnectPolicy = new ReconnectPolicy(2, TimeSpan.FromMilliseconds(10), TimeSpan.FromMilliseconds(50)),
        };
        Recorder = new FlightRecorder(Telemetry, harness.Desk.Authorization, Faults, Options.Create(settings), TimeProvider.System, NullLogger<FlightRecorder>.Instance);
        Files = new ManagedFileStore(harness.Db.Paths);
        History = NewHistory(harness.Desk);
        Export = NewExport(harness.Desk);
        Replay = new SessionReplayService(harness.Db.UnitOfWork, harness.Desk.Authorization, Options.Create(settings), TimeProvider.System);
        Vehicles = new VehicleService(harness.Db.UnitOfWork, harness.Desk.Authorization, harness.Clock);
    }

    public SecurityHarness Harness { get; }

    public AppSettings Settings { get; }

    public FaultyUnitOfWorkFactory Faults { get; }

    public TelemetryConnectionManager Telemetry { get; }

    public FlightRecorder Recorder { get; }

    public ManagedFileStore Files { get; }

    public FlightHistoryService History { get; }

    public FlightExportService Export { get; }

    public SessionReplayService Replay { get; }

    public VehicleService Vehicles { get; }

    public Guid VehicleId { get; private set; }

    public static async Task<FlightRig> CreateAsync(Action<AppSettings>? configure = null, SimulatorOptions? simulator = null, string? parentDirectory = null)
    {
        var harness = await SecurityHarness.CreateAsync(parentDirectory: parentDirectory);
        await harness.SignInAdminAsync();
        var settings = new AppSettings();
        settings.Recording.FlushIntervalMilliseconds = 50;
        configure?.Invoke(settings);
        var rig = new FlightRig(harness, settings, simulator ?? new SimulatorOptions { TickInterval = TimeSpan.FromMilliseconds(2) });
        rig.VehicleId = await rig.Vehicles.CreateAsync("Quad 1", "multirotor", null, null, Ct);
        return rig;
    }

    public FlightHistoryService NewHistory(Desk desk) => new(Harness.Db.UnitOfWork, desk.Authorization, Files, Harness.Clock);

    public FlightExportService NewExport(Desk desk) => new(Harness.Db.UnitOfWork, desk.Authorization, Files, Harness.Clock);

    /// <summary>Connects the simulator, records until at least <paramref name="records"/> are written, and stops.</summary>
    public async Task<Guid> RecordAsync(int records = 40)
    {
        await Telemetry.ConnectAsync(new TransportProfile(TransportKind.Simulator), Ct);
        var id = await Recorder.StartAsync(VehicleId, FlightSessionSource.Simulator, Ct);
        await Wait.UntilAsync(() => Recorder.Status.RecordsWritten >= records || Recorder.Status.State == RecorderState.Failed);
        await Recorder.StopAsync(Ct);
        await Telemetry.DisconnectAsync(Ct);
        return id;
    }

    /// <summary>Writes a session and records directly, as if a recording had been running.</summary>
    public async Task<Guid> SeedSessionAsync(IEnumerable<TelemetrySample> samples, FlightSessionStatus finalStatus = FlightSessionStatus.Completed, IEnumerable<long>? indexes = null, long? checkpoint = null)
    {
        var list = samples.ToList();
        var idx = (indexes ?? Enumerable.Range(0, list.Count).Select(i => (long)i)).ToList();
        var start = list.Count > 0 ? list.Min(s => s.ReceivedAtUtc) : TestDatabase.T0;
        var me = await Harness.Desk.Authorization.RequireAsync(Domain.Security.Permission.RecordFlightSessions, Ct);
        var session = FlightSession.Start(Guid.NewGuid(), VehicleId, me.UserId, FlightSessionSource.Simulator, start);
        session.Checkpoint(checkpoint ?? list.Count, 0);
        if (finalStatus == FlightSessionStatus.Completed)
        {
            session.Complete(list.Count > 0 ? list.Max(s => s.ReceivedAtUtc) : start);
        }

        await using var uow = await Harness.Db.UnitOfWork.BeginAsync(Ct);
        await uow.FlightSessions.AddAsync(session, Ct);
        await uow.FlightRecords.AppendAsync([.. list.Select((s, i) => new FlightRecord(session.Id, idx[i], s))], Ct);
        await uow.CommitAsync(Ct);
        return session.Id;
    }

    public static TelemetrySample Sample(DateTimeOffset received, DateTimeOffset? source = null, double lat = 10, double lon = 20) =>
        new()
        {
            ProtocolId = "trigun-sim/1",
            SourceId = "1",
            ReceivedAtUtc = received,
            SourceTimestampUtc = source,
            Latitude = lat,
            Longitude = lon,
            AltitudeRelativeMeters = 40,
            GroundSpeedMetersPerSecond = 12,
            BatteryRemainingPercent = 80,
        };

    public async ValueTask DisposeAsync()
    {
        await Recorder.DisposeAsync();
        await Telemetry.DisposeAsync();
        await Harness.DisposeAsync();
    }
}

internal static class Wait
{
    public static async Task UntilAsync(Func<bool> condition, int seconds = 20)
    {
        var deadline = DateTime.UtcNow.AddSeconds(seconds);
        while (!condition())
        {
            if (DateTime.UtcNow > deadline)
            {
                Assert.Fail("Condition not reached in time.");
            }

            await Task.Delay(10);
        }
    }
}

/// <summary>Passes everything through, except that it can make record writes fail or slow down.</summary>
internal sealed class FaultyUnitOfWorkFactory(IUnitOfWorkFactory inner) : IUnitOfWorkFactory
{
    private int _appends;

    /// <summary>Called before each batch append with the 1-based batch number; throw to simulate a failure.</summary>
    public Func<int, Task>? BeforeAppend { get; set; }

    public async Task<IUnitOfWork> BeginAsync(CancellationToken cancellationToken) =>
        new Wrapper(await inner.BeginAsync(cancellationToken), this);

    private sealed class Wrapper(IUnitOfWork uow, FaultyUnitOfWorkFactory owner) : IUnitOfWork
    {
        public IUserRepository Users => uow.Users;

        public IUserCredentialRepository Credentials => uow.Credentials;

        public IUserSessionRepository Sessions => uow.Sessions;

        public IVehicleProfileRepository Vehicles => uow.Vehicles;

        public IMissionRepository Missions => uow.Missions;

        public IMissionValidationRepository MissionValidations => uow.MissionValidations;

        public IMapLayerRepository MapLayers => uow.MapLayers;

        public IFlightSessionRepository FlightSessions => uow.FlightSessions;

        public IFlightRecordRepository FlightRecords => new Records(uow.FlightRecords, owner);

        public IGeofenceRepository Geofences => uow.Geofences;

        public IMediaFileRepository MediaFiles => uow.MediaFiles;

        public IAuditEventRepository AuditEvents => uow.AuditEvents;

        public Task CommitAsync(CancellationToken cancellationToken) => uow.CommitAsync(cancellationToken);

        public ValueTask DisposeAsync() => uow.DisposeAsync();
    }

    private sealed class Records(IFlightRecordRepository inner, FaultyUnitOfWorkFactory owner) : IFlightRecordRepository
    {
        public async Task AppendAsync(IReadOnlyList<FlightRecord> records, CancellationToken cancellationToken)
        {
            if (owner.BeforeAppend is { } hook)
            {
                await hook(Interlocked.Increment(ref owner._appends));
            }

            await inner.AppendAsync(records, cancellationToken);
        }

        public Task<IReadOnlyList<FlightRecord>> ReadAsync(Guid sessionId, long fromIndex, int limit, CancellationToken cancellationToken) => inner.ReadAsync(sessionId, fromIndex, limit, cancellationToken);

        public Task<IReadOnlyList<FlightRecord>> ReadForReplayAsync(Guid sessionId, ReplayCursor? after, int limit, CancellationToken cancellationToken) => inner.ReadForReplayAsync(sessionId, after, limit, cancellationToken);

        public Task<FlightRecordSequence> GetSequenceAsync(Guid sessionId, CancellationToken cancellationToken) => inner.GetSequenceAsync(sessionId, cancellationToken);

        public Task<FlightSessionSummary> SummarizeAsync(Guid sessionId, CancellationToken cancellationToken) => inner.SummarizeAsync(sessionId, cancellationToken);
    }
}

using Microsoft.Data.Sqlite;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;
using TrigunAeroOS.Application;
using TrigunAeroOS.Application.Abstractions.Files;
using TrigunAeroOS.Application.Abstractions.Persistence;
using TrigunAeroOS.Application.Abstractions.Telemetry;
using TrigunAeroOS.Application.Audit;
using TrigunAeroOS.Application.FlightLogs;
using TrigunAeroOS.Application.Maintenance;
using TrigunAeroOS.Application.Security;
using TrigunAeroOS.Application.Settings;
using TrigunAeroOS.Application.Telemetry;
using TrigunAeroOS.Application.Vehicles;
using TrigunAeroOS.Domain.FlightSessions;
using TrigunAeroOS.Domain.Telemetry;
using TrigunAeroOS.Infrastructure.FileStorage;
using TrigunAeroOS.Infrastructure.Tests.FlightLogs;

namespace TrigunAeroOS.Infrastructure.Tests.Composition;

/// <summary>
/// Phase 7: the application as it is wired for real (every Application and Infrastructure
/// registration, real settings binding, a real data folder), started, used, crashed and started
/// again. This is what the desktop's composition root builds, minus the window.
/// </summary>
public sealed class ComposedApplicationTests : IDisposable
{
    private static readonly CancellationToken Ct = CancellationToken.None;
    private readonly string _root = Path.Combine(Path.GetTempPath(), "trigun-composed-" + Guid.NewGuid().ToString("N"));

    [Fact]
    public async Task Every_registered_service_can_be_built()
    {
        await using var app = Compose();
        var failures = new List<string>();
        foreach (var type in app.Registrations)
        {
            try
            {
                Assert.NotNull(app.Services.GetRequiredService(type));
            }
#pragma warning disable CA1031 // Collect every failure, then report them together.
            catch (Exception ex)
#pragma warning restore CA1031
            {
                failures.Add(type.Name + ": " + ex.Message);
            }
        }

        Assert.Empty(failures);
        Assert.True(app.Registrations.Count > 30);
    }

    [Fact]
    public async Task Startup_creates_the_database_and_opens_as_the_local_administrator()
    {
        await using var app = Compose();
        await StartAsync(app.Services);

        var result = await app.Services.GetRequiredService<AuthenticationService>().SignInAutomaticallyAsync(Ct);
        Assert.True(result.Succeeded);
        Assert.Equal(AuthenticationService.LocalAdministratorUsername, result.Principal!.Username);
        Assert.True(await app.Services.GetRequiredService<IDatabaseMaintenance>().CheckIntegrityAsync(Ct));
    }

    [Fact]
    public async Task A_crash_while_recording_is_recovered_on_the_next_start()
    {
        Guid sessionId;
        long writtenBeforeCrash;

        // First run: open, connect the simulator, record, then "crash" (nothing is stopped or closed).
        var first = Compose();
        await StartAsync(first.Services);
        await first.Services.GetRequiredService<AuthenticationService>().SignInAutomaticallyAsync(Ct);
        var vehicleId = await first.Services.GetRequiredService<VehicleService>().CreateAsync("Quad 1", "multirotor", null, null, Ct);
        var telemetry = first.Services.GetRequiredService<TelemetryConnectionManager>();
        var recorder = first.Services.GetRequiredService<FlightRecorder>();
        await telemetry.ConnectAsync(new TransportProfile(TransportKind.Simulator), Ct);
        sessionId = await recorder.StartAsync(vehicleId, FlightSessionSource.Simulator, Ct);
        await Wait.UntilAsync(() => recorder.Status.RecordsWritten >= 50);

        // Cut the data off and let the last batch land, as if the process died right after it.
        await telemetry.DisconnectAsync(Ct);
        await Task.Delay(300);
        writtenBeforeCrash = recorder.Status.RecordsWritten;

        // A second copy cannot start while the first is alive: it would take the live recording
        // for a crashed one (this was a real defect, found by this test).
        Assert.Throws<ApplicationAlreadyRunningException>(() => Compose());

        // The process dies: the operating system releases its file lock. Nothing else of the
        // first run is stopped, closed or disposed, because a dead process runs no more code.
        first.Lock.Dispose();

        // Second run over the same data folder.
        await using (var second = Compose())
        {
            var startup = await StartAsync(second.Services);
            Assert.Equal(1, startup.InterruptedSessions);
            Assert.Equal(1, startup.ClosedSignIns);

            Assert.True((await second.Services.GetRequiredService<AuthenticationService>().SignInAutomaticallyAsync(Ct)).Succeeded);
            var session = await second.Services.GetRequiredService<FlightHistoryService>().GetAsync(sessionId, Ct);
            Assert.NotNull(session);
            Assert.Equal(FlightSessionStatus.Recovered, session.Status);
            Assert.True(session.RecordCount >= writtenBeforeCrash - 1, $"{session.RecordCount} recovered, {writtenBeforeCrash} written");

            // The recovered flight is usable: it exports and the export verifies.
            var export = second.Services.GetRequiredService<FlightExportService>();
            var file = await export.ExportAsync(sessionId, FlightExportFormat.Native, Ct);
            Assert.Equal(session.RecordCount, file.RecordCount);
            Assert.True((await export.VerifyAsync(file.FileName, Ct)).IsVerified);
        }
    }

    [Fact]
    public async Task The_lock_is_released_on_a_normal_exit()
    {
        var first = Compose();
        await first.DisposeAsync();
        await using var second = Compose();
        Assert.NotNull(second.Lock);
    }

    [Fact]
    public async Task Backup_and_restore_through_the_application_sign_everyone_out_and_are_audited()
    {
        await using var app = Compose();
        await StartAsync(app.Services);
        var auth = app.Services.GetRequiredService<AuthenticationService>();
        await auth.SignInAutomaticallyAsync(Ct);
        var admin = app.Services.GetRequiredService<DatabaseAdministrationService>();
        var vehicles = app.Services.GetRequiredService<VehicleService>();

        await vehicles.CreateAsync("Before backup", "multirotor", null, null, Ct);
        var backup = await admin.BackupAsync(Ct);
        Assert.True(File.Exists(backup));
        await vehicles.CreateAsync("After backup", "multirotor", null, null, Ct);

        await admin.RestoreAsync(backup, Ct);
        Assert.Null(app.Services.GetRequiredService<ISessionContext>().Current);

        Assert.True((await auth.SignInAutomaticallyAsync(Ct)).Succeeded);
        var names = (await vehicles.ListAsync(new PageRequest(0, 50), Ct)).Select(v => v.Name).ToList();
        Assert.Contains("Before backup", names);
        Assert.DoesNotContain("After backup", names);

        var audit = await app.Services.GetRequiredService<AuditQueryService>()
            .SearchAsync(new AuditQuery(DateTimeOffset.UnixEpoch, DateTimeOffset.MaxValue) { EventTypePrefix = SecurityEventTypes.DatabaseRestored }, new PageRequest(0, 10), Ct);
        Assert.Single(audit);
    }

    [Fact]
    public async Task Backup_needs_permission()
    {
        await using var app = Compose();
        await StartAsync(app.Services);
        var denied = await Assert.ThrowsAsync<AuthorizationDeniedException>(() => app.Services.GetRequiredService<DatabaseAdministrationService>().BackupAsync(Ct));
        Assert.Equal(DenialReason.NotSignedIn, denied.Reason);
    }

    public void Dispose()
    {
        SqliteConnection.ClearAllPools();
        try
        {
            Directory.Delete(_root, recursive: true);
        }
        catch (IOException)
        {
            // A file still held by a background task; the temp folder is cleaned up by the OS.
        }
    }

    /// <summary>The same start-up steps as the desktop's App.OnStartup, in the same order.</summary>
    private static async Task<(int InterruptedSessions, int ClosedSignIns)> StartAsync(IServiceProvider services)
    {
        await services.GetRequiredService<IDatabaseMaintenance>().InitializeAsync(Ct);
        var interrupted = await services.GetRequiredService<FlightSessionRecoveryService>().MarkInterruptedSessionsAsync(Ct);
        var closed = await services.GetRequiredService<AuthenticationService>().CloseOrphanedSessionsAsync(Ct);
        return (interrupted, closed);
    }

    private ComposedApp Compose()
    {
        var configuration = new ConfigurationBuilder()
            .AddInMemoryCollection(new Dictionary<string, string?>
            {
                ["TrigunAeroOS:DataDirectory"] = _root,
                ["TrigunAeroOS:DatabasePath"] = "Data/trigun-aeroos.db",
                ["TrigunAeroOS:Recording:FlushIntervalMilliseconds"] = "50",
            })
            .Build();

        var paths = AppDataPaths.FromSettings(new AppSettings { DataDirectory = _root, DatabasePath = "Data/trigun-aeroos.db" }, AppEnvironment.Development, _root);
        paths.EnsureCreated();
        var instanceLock = DataFolderLock.Acquire(paths);

        var services = new ServiceCollection();
        services.AddSingleton<ILoggerFactory>(NullLoggerFactory.Instance);
        services.AddSingleton(typeof(ILogger<>), typeof(Logger<>));
        services.AddTrigunApplication().AddTrigunInfrastructure(configuration, AppEnvironment.Development, typeof(ComposedApplicationTests).Assembly, _root);
        var registrations = services
            .Where(d => !d.ServiceType.IsGenericTypeDefinition && d.ServiceType.Namespace?.StartsWith("TrigunAeroOS", StringComparison.Ordinal) == true)
            .Select(d => d.ServiceType)
            .Distinct()
            .ToList();
        var provider = services.BuildServiceProvider(new ServiceProviderOptions { ValidateOnBuild = true, ValidateScopes = true });
        return new ComposedApp(provider, registrations, instanceLock);
    }

    private sealed class ComposedApp(ServiceProvider services, IReadOnlyList<Type> registrations, DataFolderLock instanceLock) : IAsyncDisposable
    {
        public ServiceProvider Services { get; } = services;

        public IReadOnlyList<Type> Registrations { get; } = registrations;

        public DataFolderLock Lock { get; } = instanceLock;

        public async ValueTask DisposeAsync()
        {
            await Services.DisposeAsync();
            Lock.Dispose();
        }
    }
}

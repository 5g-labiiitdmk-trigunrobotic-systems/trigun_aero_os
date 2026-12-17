using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Options;
using TrigunAeroOS.Application.Audit;
using TrigunAeroOS.Application.Diagnostics;
using TrigunAeroOS.Application.FlightLogs;
using TrigunAeroOS.Application.Maintenance;
using TrigunAeroOS.Application.Maps;
using TrigunAeroOS.Application.Missions;
using TrigunAeroOS.Application.Replay;
using TrigunAeroOS.Application.Security;
using TrigunAeroOS.Application.Settings;
using TrigunAeroOS.Application.Telemetry;
using TrigunAeroOS.Application.Users;
using TrigunAeroOS.Application.Vehicles;
using TrigunAeroOS.Application.Video;

namespace TrigunAeroOS.Application;

/// <summary>Registers application-layer services.</summary>
public static class ApplicationServiceCollectionExtensions
{
    public static IServiceCollection AddTrigunApplication(this IServiceCollection services)
    {
        ArgumentNullException.ThrowIfNull(services);

        services.AddOptions<AppSettings>().ValidateOnStart();
        services.AddSingleton<IValidateOptions<AppSettings>, AppSettingsValidator>();
        services.AddSingleton(TimeProvider.System);
        services.AddSingleton<FlightSessionRecoveryService>();

        services.AddSingleton<SessionContext>();
        services.AddSingleton<ISessionContext>(sp => sp.GetRequiredService<SessionContext>());
        services.AddSingleton<AuthorizationService>();
        services.AddSingleton<AuthenticationService>();
        services.AddSingleton<FirstRunSetupService>();
        services.AddSingleton<UserAdministrationService>();
        services.AddSingleton<AuditQueryService>();
        services.AddSingleton<DatabaseAdministrationService>();
        services.AddSingleton<AdministratorRecoveryService>();

        services.AddSingleton<VehicleService>();
        services.AddSingleton<MissionService>();
        services.AddSingleton<MapLayerService>();
        services.AddSingleton<TelemetryConnectionManager>();
        services.AddSingleton<Simulation.SimulatorControlService>();
        services.AddSingleton<Simulation.GamepadSimulatorControl>();

        services.AddSingleton<FlightRecorder>();
        services.AddSingleton<FlightHistoryService>();
        services.AddSingleton<FlightExportService>();
        services.AddSingleton<SessionReplayService>();
        services.AddSingleton<GeofenceService>();
        services.AddSingleton<VideoStreamMonitor>();
        services.AddSingleton<DiagnosticsService>();

        return services;
    }
}

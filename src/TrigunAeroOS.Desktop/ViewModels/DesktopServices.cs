using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using TrigunAeroOS.Application.Abstractions.Files;
using TrigunAeroOS.Application.Abstractions.Maps;
using TrigunAeroOS.Application.Abstractions.Telemetry;
using TrigunAeroOS.Application.Audit;
using TrigunAeroOS.Application.Diagnostics;
using TrigunAeroOS.Application.FlightLogs;
using TrigunAeroOS.Application.Missions;
using TrigunAeroOS.Application.Replay;
using TrigunAeroOS.Application.Security;
using TrigunAeroOS.Application.Settings;
using TrigunAeroOS.Application.Simulation;
using TrigunAeroOS.Application.Telemetry;
using TrigunAeroOS.Application.Users;
using TrigunAeroOS.Application.Vehicles;
using TrigunAeroOS.Application.Video;

namespace TrigunAeroOS.Desktop.ViewModels;

/// <summary>
/// The Application services the screens use, gathered so page constructors stay short. Only
/// Application types appear here: views never reach the database, files or hardware directly
/// (Phase 6 acceptance; ADR-0002).
/// </summary>
public sealed record DesktopServices(
    AuthenticationService Authentication,
    FirstRunSetupService Setup,
    UserAdministrationService Users,
    AuditQueryService Audit,
    ISessionContext Session,
    TelemetryConnectionManager Telemetry,
    ITelemetrySourceCatalog TelemetrySources,
    SimulatorControlService SimulatorControl,
    GamepadSimulatorControl Gamepad,
    FlightRecorder Recorder,
    FlightHistoryService History,
    FlightExportService Export,
    SessionReplayService Replay,
    MissionService Missions,
    GeofenceService Geofences,
    VehicleService Vehicles,
    VideoStreamMonitor Video,
    DiagnosticsService Diagnostics,
    IStorageHealthProbe Storage,
    IUserPreferenceStore Preferences,
    IMapTileProvider MapTiles,
    IOptions<AppSettings> Settings,
    TimeProvider Time,
    ILoggerFactory LoggerFactory);

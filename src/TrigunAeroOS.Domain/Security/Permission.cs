namespace TrigunAeroOS.Domain.Security;

/// <summary>
/// Operations that need authorization (IAM-003, SEC-004). Every application service names the
/// permission it requires; anything not granted is denied.
/// There is deliberately no permission for sending commands to a vehicle: that capability does
/// not exist until a separate safety specification is approved.
/// </summary>
#pragma warning disable CA1711 // "Permission" is the domain term from the blueprint (IAM-003), not a .NET type-suffix convention.
public enum Permission
#pragma warning restore CA1711
{
    ViewVehicles,
    ManageVehicles,
    ViewMissions,
    EditMissions,
    ArchiveMissions,
    ViewFlightSessions,
    RecordFlightSessions,
    ViewAuditLog,
    ManageUsers,
    BackupDatabase,
    RestoreDatabase,

    /// <summary>Open a telemetry source (simulator or replay in this build). Receive-only: no command path exists.</summary>
    ConnectTelemetrySources,
    ViewMapLayers,
    ManageMapLayers,

    // Phase 5.
    ExportFlightData,
    ConnectVideoSources,
    ViewDiagnostics,
}

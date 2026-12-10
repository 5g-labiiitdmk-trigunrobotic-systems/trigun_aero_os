using System.Collections.Frozen;
using TrigunAeroOS.Domain.Users;

namespace TrigunAeroOS.Domain.Security;

/// <summary>
/// The role/permission matrix (IAM-002). Roles are Proposed in the blueprint, so this matrix is
/// a reviewed starting point recorded in ADR-0009, not a final product decision.
/// Permissions are granted explicitly per role; nothing is inherited implicitly.
/// </summary>
public static class RolePermissions
{
    private static readonly Permission[] ViewerSet =
    [
        Permission.ViewVehicles,
        Permission.ViewMissions,
        Permission.ViewFlightSessions,
        Permission.ViewMapLayers,
    ];

    private static readonly FrozenDictionary<UserRole, FrozenSet<Permission>> Matrix = new Dictionary<UserRole, FrozenSet<Permission>>
    {
        [UserRole.Viewer] = ViewerSet.ToFrozenSet(),
        [UserRole.Analyst] = ViewerSet.Concat([Permission.ExportFlightData]).ToFrozenSet(),
        [UserRole.Planner] = ViewerSet.Concat([Permission.EditMissions, Permission.ArchiveMissions, Permission.ManageMapLayers]).ToFrozenSet(),
        [UserRole.Operator] = ViewerSet.Concat([Permission.RecordFlightSessions, Permission.ConnectTelemetrySources, Permission.ConnectVideoSources, Permission.ExportFlightData, Permission.ViewDiagnostics]).ToFrozenSet(),
        [UserRole.Administrator] = Enum.GetValues<Permission>().ToFrozenSet(),
    }.ToFrozenDictionary();

    public static bool Grants(UserRole role, Permission permission) =>
        Matrix.TryGetValue(role, out var permissions) && permissions.Contains(permission);

    public static IReadOnlySet<Permission> For(UserRole role) =>
        Matrix.TryGetValue(role, out var permissions) ? permissions : FrozenSet<Permission>.Empty;
}

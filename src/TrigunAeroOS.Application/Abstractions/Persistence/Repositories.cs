using TrigunAeroOS.Domain.Audit;
using TrigunAeroOS.Domain.FlightSessions;
using TrigunAeroOS.Domain.Maps;
using TrigunAeroOS.Domain.Missions;
using TrigunAeroOS.Domain.Missions.Validation;
using TrigunAeroOS.Domain.Security;
using TrigunAeroOS.Domain.Users;
using TrigunAeroOS.Domain.Vehicles;

namespace TrigunAeroOS.Application.Abstractions.Persistence;

/// <summary>Stores user accounts. Usernames are unique, ignoring case.</summary>
public interface IUserRepository
{
    Task AddAsync(User user, CancellationToken cancellationToken);

    Task UpdateAsync(User user, CancellationToken cancellationToken);

    Task<User?> GetByIdAsync(Guid id, CancellationToken cancellationToken);

    Task<User?> GetByUsernameAsync(string username, CancellationToken cancellationToken);

    Task<IReadOnlyList<User>> ListAsync(PageRequest page, CancellationToken cancellationToken);

    Task<int> CountAsync(CancellationToken cancellationToken);

    Task<int> CountActiveInRoleAsync(UserRole role, CancellationToken cancellationToken);
}

/// <summary>Stores password hashes and sign-in failure state. Kept apart from user profiles.</summary>
public interface IUserCredentialRepository
{
    Task AddAsync(UserCredential credential, CancellationToken cancellationToken);

    Task UpdateAsync(UserCredential credential, CancellationToken cancellationToken);

    Task<UserCredential?> GetByUserIdAsync(Guid userId, CancellationToken cancellationToken);
}

/// <summary>Stores sign-in sessions.</summary>
public interface IUserSessionRepository
{
    Task AddAsync(UserSession session, CancellationToken cancellationToken);

    Task UpdateAsync(UserSession session, CancellationToken cancellationToken);

    Task<UserSession?> GetByIdAsync(Guid id, CancellationToken cancellationToken);

    /// <summary>Sessions that have not ended, for one user or (when null) for everyone.</summary>
    Task<IReadOnlyList<UserSession>> ListOpenAsync(Guid? userId, CancellationToken cancellationToken);
}

/// <summary>Stores vehicle profiles.</summary>
public interface IVehicleProfileRepository
{
    Task AddAsync(VehicleProfile vehicle, CancellationToken cancellationToken);

    Task UpdateAsync(VehicleProfile vehicle, CancellationToken cancellationToken);

    Task<VehicleProfile?> GetByIdAsync(Guid id, CancellationToken cancellationToken);

    Task<IReadOnlyList<VehicleProfile>> ListAsync(PageRequest page, CancellationToken cancellationToken);
}

/// <summary>Stores mission validation results. Readiness is derived from the latest result (MIS-008).</summary>
public interface IMissionValidationRepository
{
    Task AddAsync(MissionValidationResult result, Guid validatedByUserId, CancellationToken cancellationToken);

    Task<MissionValidationResult?> GetLatestAsync(Guid missionId, CancellationToken cancellationToken);
}

/// <summary>Stores imported map layer metadata (GIS-004).</summary>
public interface IMapLayerRepository
{
    Task AddAsync(MapLayer layer, CancellationToken cancellationToken);

    Task<MapLayer?> GetByIdAsync(Guid id, CancellationToken cancellationToken);

    Task<IReadOnlyList<MapLayer>> ListAsync(PageRequest page, CancellationToken cancellationToken);
}

/// <summary>Summary row for mission lists, without loading waypoints.</summary>
public sealed record MissionSummary(Guid Id, string Name, MissionStatus Status, Guid OwnerUserId, Guid? VehicleId, int WaypointCount, DateTimeOffset UpdatedAtUtc);

/// <summary>Stores missions together with their ordered waypoints.</summary>
public interface IMissionRepository
{
    Task AddAsync(Mission mission, CancellationToken cancellationToken);

    /// <summary>Saves mission fields and replaces its waypoints.</summary>
    Task UpdateAsync(Mission mission, CancellationToken cancellationToken);

    Task<Mission?> GetByIdAsync(Guid id, CancellationToken cancellationToken);

    Task<IReadOnlyList<MissionSummary>> ListAsync(bool includeArchived, PageRequest page, CancellationToken cancellationToken);
}

/// <summary>Stores flight-session records.</summary>
public interface IFlightSessionRepository
{
    Task AddAsync(FlightSession session, CancellationToken cancellationToken);

    Task UpdateAsync(FlightSession session, CancellationToken cancellationToken);

    Task<FlightSession?> GetByIdAsync(Guid id, CancellationToken cancellationToken);

    Task<IReadOnlyList<FlightSession>> ListByStatusAsync(FlightSessionStatus status, PageRequest page, CancellationToken cancellationToken);

    /// <summary>Most recent first.</summary>
    Task<IReadOnlyList<FlightSession>> ListAsync(PageRequest page, CancellationToken cancellationToken);
}

/// <summary>Append-only audit store. There is deliberately no update or delete.</summary>
public interface IAuditEventRepository
{
    Task AppendAsync(AuditEvent auditEvent, CancellationToken cancellationToken);

    /// <summary>Events with <c>fromUtc &lt;= OccurredAtUtc &lt; toUtc</c>, oldest first.</summary>
    Task<IReadOnlyList<AuditEvent>> ListAsync(DateTimeOffset fromUtc, DateTimeOffset toUtc, PageRequest page, CancellationToken cancellationToken);
}

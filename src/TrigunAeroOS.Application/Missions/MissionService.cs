using TrigunAeroOS.Application.Abstractions.Gis;
using TrigunAeroOS.Application.Abstractions.Persistence;
using TrigunAeroOS.Application.Security;
using TrigunAeroOS.Domain.Audit;
using TrigunAeroOS.Domain.Common;
using TrigunAeroOS.Domain.Missions;
using TrigunAeroOS.Domain.Missions.Validation;
using TrigunAeroOS.Domain.Security;
using TrigunAeroOS.Domain.Vehicles;

namespace TrigunAeroOS.Application.Missions;

/// <summary>Whether a mission may be called ready, and why (MIS-008).</summary>
public sealed record MissionReadiness(bool IsReady, string Reason, MissionValidationResult? LatestValidation);

/// <summary>Result of a file import: the new mission's id, or every problem found.</summary>
public sealed record MissionImportResult(Guid? MissionId, IReadOnlyList<string> Errors)
{
    public bool Succeeded => MissionId is not null;
}

/// <summary>
/// Mission use cases (MIS-001 to MIS-008). Missions are planning data only: nothing here sends
/// anything to a vehicle. "Ready" is never stored; it is worked out from the latest validation
/// and holds only while the mission, its vehicle and the vehicle's limits are unchanged.
/// </summary>
public sealed class MissionService(IUnitOfWorkFactory unitOfWorkFactory, AuthorizationService authorization, IGeometryService geometry, TimeProvider timeProvider)
{
    public async Task<IReadOnlyList<MissionSummary>> ListAsync(bool includeArchived, PageRequest page, CancellationToken cancellationToken)
    {
        await authorization.RequireAsync(Permission.ViewMissions, cancellationToken).ConfigureAwait(false);
        await using var uow = await unitOfWorkFactory.BeginAsync(cancellationToken).ConfigureAwait(false);
        return await uow.Missions.ListAsync(includeArchived, page, cancellationToken).ConfigureAwait(false);
    }

    public async Task<Mission?> GetAsync(Guid id, CancellationToken cancellationToken)
    {
        await authorization.RequireAsync(Permission.ViewMissions, cancellationToken).ConfigureAwait(false);
        await using var uow = await unitOfWorkFactory.BeginAsync(cancellationToken).ConfigureAwait(false);
        return await uow.Missions.GetByIdAsync(id, cancellationToken).ConfigureAwait(false);
    }

    public async Task<Guid> CreateAsync(string name, Guid? vehicleId, CancellationToken cancellationToken)
    {
        var actor = await authorization.RequireAsync(Permission.EditMissions, cancellationToken).ConfigureAwait(false);
        var now = timeProvider.GetUtcNow();
        var mission = Mission.Create(Guid.NewGuid(), actor.UserId, name, vehicleId, now);
        await using var uow = await unitOfWorkFactory.BeginAsync(cancellationToken).ConfigureAwait(false);
        await uow.Missions.AddAsync(mission, cancellationToken).ConfigureAwait(false);
        await AuditAsync(uow, actor, MissionEventTypes.MissionCreated, mission.Id, now, cancellationToken).ConfigureAwait(false);
        await uow.CommitAsync(cancellationToken).ConfigureAwait(false);
        return mission.Id;
    }

    public Task RenameAsync(Guid id, string name, CancellationToken cancellationToken) =>
        EditAsync(id, Permission.EditMissions, MissionEventTypes.MissionRenamed, (m, now) => m.Rename(name, now), cancellationToken);

    public Task AssignVehicleAsync(Guid id, Guid? vehicleId, CancellationToken cancellationToken) =>
        EditAsync(id, Permission.EditMissions, MissionEventTypes.MissionVehicleChanged, (m, now) => m.AssignVehicle(vehicleId, now), cancellationToken);

    /// <summary>Replaces all waypoints in one step, the way an editor saves.</summary>
    public Task SetWaypointsAsync(Guid id, IReadOnlyList<Waypoint> waypoints, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(waypoints);
        return EditAsync(id, Permission.EditMissions, MissionEventTypes.MissionWaypointsChanged, (m, now) =>
        {
            while (m.Waypoints.Count > 0)
            {
                m.RemoveWaypointAt(m.Waypoints.Count - 1, now);
            }

            foreach (var w in waypoints)
            {
                m.AddWaypoint(w, now);
            }
        }, cancellationToken, ("waypointCount", waypoints.Count));
    }

    public Task ArchiveAsync(Guid id, CancellationToken cancellationToken) =>
        EditAsync(id, Permission.ArchiveMissions, MissionEventTypes.MissionArchived, (m, now) => m.Archive(now), cancellationToken);

    public async Task<Guid> DuplicateAsync(Guid id, string newName, CancellationToken cancellationToken)
    {
        var actor = await authorization.RequireAsync(Permission.EditMissions, cancellationToken).ConfigureAwait(false);
        var now = timeProvider.GetUtcNow();
        await using var uow = await unitOfWorkFactory.BeginAsync(cancellationToken).ConfigureAwait(false);
        var source = await RequireMissionAsync(uow, id, cancellationToken).ConfigureAwait(false);
        var copy = source.Duplicate(Guid.NewGuid(), actor.UserId, newName, now);
        await uow.Missions.AddAsync(copy, cancellationToken).ConfigureAwait(false);
        await AuditAsync(uow, actor, MissionEventTypes.MissionDuplicated, copy.Id, now, cancellationToken, ("sourceMissionId", source.Id)).ConfigureAwait(false);
        await uow.CommitAsync(cancellationToken).ConfigureAwait(false);
        return copy.Id;
    }

    /// <summary>Runs every validation layer, stores the result, and returns it.</summary>
    public async Task<MissionValidationResult> ValidateAsync(Guid id, CancellationToken cancellationToken)
    {
        var actor = await authorization.RequireAsync(Permission.EditMissions, cancellationToken).ConfigureAwait(false);
        var now = timeProvider.GetUtcNow();
        await using var uow = await unitOfWorkFactory.BeginAsync(cancellationToken).ConfigureAwait(false);
        var mission = await RequireMissionAsync(uow, id, cancellationToken).ConfigureAwait(false);
        var vehicle = await LoadVehicleAsync(uow, mission, cancellationToken).ConfigureAwait(false);
        var geofences = await uow.Geofences.ListByMissionAsync(mission.Id, cancellationToken).ConfigureAwait(false);
        var result = MissionValidator.Validate(mission, vehicle, now, [.. geofences]);
        var geofenceIssues = GeofenceChecks.Check(mission, geofences, geometry).ToArray();
        if (geofenceIssues.Length > 0)
        {
            result = result with { Issues = [.. result.Issues, .. geofenceIssues] };
        }

        // Layer 7: the mission must survive a write and read of its file format unchanged.
        if (ExportRoundTripProblem(mission, vehicle?.Name, now) is { } problem)
        {
            result = result with { Issues = [.. result.Issues, new ValidationIssue("export.round_trip", IssueSeverity.Error, ValidationLayer.Export, problem)] };
        }

        await uow.MissionValidations.AddAsync(result, actor.UserId, cancellationToken).ConfigureAwait(false);
        await AuditAsync(uow, actor, MissionEventTypes.MissionValidated, mission.Id, now, cancellationToken, ("valid", result.IsValid), ("errors", result.Errors.Count), ("warnings", result.Warnings.Count), ("ruleSet", result.RuleSetVersion)).ConfigureAwait(false);
        await uow.CommitAsync(cancellationToken).ConfigureAwait(false);
        return result;
    }

    public async Task<MissionReadiness> GetReadinessAsync(Guid id, CancellationToken cancellationToken)
    {
        await authorization.RequireAsync(Permission.ViewMissions, cancellationToken).ConfigureAwait(false);
        await using var uow = await unitOfWorkFactory.BeginAsync(cancellationToken).ConfigureAwait(false);
        var mission = await RequireMissionAsync(uow, id, cancellationToken).ConfigureAwait(false);
        var latest = await uow.MissionValidations.GetLatestAsync(id, cancellationToken).ConfigureAwait(false);
        if (mission.Status == MissionStatus.Archived)
        {
            return new MissionReadiness(false, "The mission is archived.", latest);
        }

        if (latest is null)
        {
            return new MissionReadiness(false, "The mission has not been validated.", null);
        }

        if (!string.Equals(latest.RuleSetVersion, MissionValidator.RuleSetVersion, StringComparison.Ordinal))
        {
            return new MissionReadiness(false, "Validation rules have changed since the last check. Run the check again.", latest);
        }

        var vehicle = await LoadVehicleAsync(uow, mission, cancellationToken).ConfigureAwait(false);
        var geofences = await uow.Geofences.ListByMissionAsync(mission.Id, cancellationToken).ConfigureAwait(false);
        if (!string.Equals(latest.ContentHash, MissionFingerprint.Compute(mission, vehicle, geofences), StringComparison.Ordinal))
        {
            return new MissionReadiness(false, "The mission, its geofences or its vehicle limits changed after the last check. Run the check again.", latest);
        }

        return latest.IsValid
            ? new MissionReadiness(true, "Validated with no errors.", latest)
            : new MissionReadiness(false, "The last validation found errors.", latest);
    }

    public async Task<string> ExportAsync(Guid id, CancellationToken cancellationToken)
    {
        var actor = await authorization.RequireAsync(Permission.ViewMissions, cancellationToken).ConfigureAwait(false);
        var now = timeProvider.GetUtcNow();
        await using var uow = await unitOfWorkFactory.BeginAsync(cancellationToken).ConfigureAwait(false);
        var mission = await RequireMissionAsync(uow, id, cancellationToken).ConfigureAwait(false);
        var vehicle = await LoadVehicleAsync(uow, mission, cancellationToken).ConfigureAwait(false);
        if (ExportRoundTripProblem(mission, vehicle?.Name, now) is { } problem)
        {
            throw new DomainValidationException(problem);
        }

        var json = MissionFileFormat.Write(mission, vehicle?.Name, now);
        await AuditAsync(uow, actor, MissionEventTypes.MissionExported, mission.Id, now, cancellationToken).ConfigureAwait(false);
        await uow.CommitAsync(cancellationToken).ConfigureAwait(false);
        return json;
    }

    /// <summary>Creates a new Draft mission from a file's text. The vehicle is chosen afterwards.</summary>
    public async Task<MissionImportResult> ImportAsync(string json, CancellationToken cancellationToken)
    {
        var actor = await authorization.RequireAsync(Permission.EditMissions, cancellationToken).ConfigureAwait(false);
        var (parsed, errors) = MissionFileFormat.Read(json);
        if (parsed is null)
        {
            return new MissionImportResult(null, errors);
        }

        var now = timeProvider.GetUtcNow();
        var mission = Mission.Create(Guid.NewGuid(), actor.UserId, parsed.Name, null, now);
        foreach (var w in parsed.Waypoints)
        {
            mission.AddWaypoint(w, now);
        }

        await using var uow = await unitOfWorkFactory.BeginAsync(cancellationToken).ConfigureAwait(false);
        await uow.Missions.AddAsync(mission, cancellationToken).ConfigureAwait(false);
        await AuditAsync(uow, actor, MissionEventTypes.MissionImported, mission.Id, now, cancellationToken, ("waypointCount", mission.Waypoints.Count)).ConfigureAwait(false);
        await uow.CommitAsync(cancellationToken).ConfigureAwait(false);
        return new MissionImportResult(mission.Id, []);
    }

    /// <summary>Writes the mission to the file format, reads it back and compares (blueprint 7.4 layer 7).</summary>
    internal static string? ExportRoundTripProblem(Mission mission, string? vehicleName, DateTimeOffset now)
    {
        var (back, errors) = MissionFileFormat.Read(MissionFileFormat.Write(mission, vehicleName, now));
        if (back is null)
        {
            return "The exported file could not be read back: " + string.Join(" ", errors);
        }

        return back.Name == mission.Name && back.Waypoints.SequenceEqual(mission.Waypoints)
            ? null
            : "The exported file does not read back identical to the mission.";
    }

    private async Task EditAsync(Guid id, Permission permission, string eventType, Action<Mission, DateTimeOffset> change, CancellationToken cancellationToken, params (string Key, object? Value)[] details)
    {
        var actor = await authorization.RequireAsync(permission, cancellationToken).ConfigureAwait(false);
        var now = timeProvider.GetUtcNow();
        await using var uow = await unitOfWorkFactory.BeginAsync(cancellationToken).ConfigureAwait(false);
        var mission = await RequireMissionAsync(uow, id, cancellationToken).ConfigureAwait(false);
        change(mission, now);
        await uow.Missions.UpdateAsync(mission, cancellationToken).ConfigureAwait(false);
        await AuditAsync(uow, actor, eventType, mission.Id, now, cancellationToken, details).ConfigureAwait(false);
        await uow.CommitAsync(cancellationToken).ConfigureAwait(false);
    }

    private static async Task<Mission> RequireMissionAsync(IUnitOfWork uow, Guid id, CancellationToken cancellationToken) =>
        await uow.Missions.GetByIdAsync(id, cancellationToken).ConfigureAwait(false)
        ?? throw new PersistenceException(PersistenceErrorKind.NotFound, "The mission does not exist.");

    private static async Task<VehicleProfile?> LoadVehicleAsync(IUnitOfWork uow, Mission mission, CancellationToken cancellationToken) =>
        mission.VehicleId is { } vehicleId ? await uow.Vehicles.GetByIdAsync(vehicleId, cancellationToken).ConfigureAwait(false) : null;

    private static Task AuditAsync(IUnitOfWork uow, AuthorizedUser actor, string eventType, Guid missionId, DateTimeOffset now, CancellationToken cancellationToken, params (string Key, object? Value)[] details) =>
        uow.AuditEvents.AppendAsync(
            AuditEvent.Create(Guid.NewGuid(), actor.UserId, eventType, "mission", missionId.ToString(), now, details.Length == 0 ? null : AuditDetails.Of(details)),
            cancellationToken);
}

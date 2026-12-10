using TrigunAeroOS.Application.Abstractions.Gis;
using TrigunAeroOS.Application.Abstractions.Persistence;
using TrigunAeroOS.Application.FlightLogs;
using TrigunAeroOS.Application.Security;
using TrigunAeroOS.Domain.Audit;
using TrigunAeroOS.Domain.Common;
using TrigunAeroOS.Domain.Geofences;
using TrigunAeroOS.Domain.Security;

namespace TrigunAeroOS.Application.Missions;

/// <summary>A geofence as entered: corners in WGS 84, first and last equal.</summary>
public sealed record GeofenceInput(string Name, GeofenceZoneType ZoneType, IReadOnlyList<GeoCoordinate> Exterior, IReadOnlyList<IReadOnlyList<GeoCoordinate>>? Holes, string? Source);

/// <summary>The saved geofence, or every reason it was refused.</summary>
public sealed record GeofenceSaveResult(Geofence? Geofence, IReadOnlyList<string> Errors)
{
    public bool Succeeded => Geofence is not null;
}

/// <summary>
/// Mission geofences (GEO-001 to GEO-005). Shapes are checked for range, closure and topology
/// before saving; invalid or self-intersecting polygons are refused with the reason, and the
/// refusal is audited. Each change bumps the version, which withdraws mission readiness.
/// </summary>
public sealed class GeofenceService(IUnitOfWorkFactory unitOfWorkFactory, AuthorizationService authorization, IGeometryService geometry, TimeProvider timeProvider)
{
    public async Task<IReadOnlyList<Geofence>> ListAsync(Guid missionId, CancellationToken cancellationToken)
    {
        await authorization.RequireAsync(Permission.ViewMissions, cancellationToken).ConfigureAwait(false);
        await using var uow = await unitOfWorkFactory.BeginAsync(cancellationToken).ConfigureAwait(false);
        return await uow.Geofences.ListByMissionAsync(missionId, cancellationToken).ConfigureAwait(false);
    }

    public async Task<GeofenceSaveResult> CreateAsync(Guid missionId, GeofenceInput input, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(input);
        var actor = await authorization.RequireAsync(Permission.EditMissions, cancellationToken).ConfigureAwait(false);
        var now = timeProvider.GetUtcNow();
        Geofence geofence;
        try
        {
            geofence = Geofence.Create(Guid.NewGuid(), missionId, input.Name, input.ZoneType, input.Exterior, input.Holes, input.Source, actor.UserId, now);
        }
        catch (DomainValidationException ex)
        {
            return await RejectAsync(actor.UserId, missionId, [ex.Message], now, cancellationToken).ConfigureAwait(false);
        }

        var problems = geometry.ValidatePolygon(geofence.Exterior, geofence.Holes);
        if (problems.Count > 0)
        {
            return await RejectAsync(actor.UserId, missionId, problems, now, cancellationToken).ConfigureAwait(false);
        }

        await using var uow = await unitOfWorkFactory.BeginAsync(cancellationToken).ConfigureAwait(false);
        _ = await uow.Missions.GetByIdAsync(missionId, cancellationToken).ConfigureAwait(false)
            ?? throw new PersistenceException(PersistenceErrorKind.NotFound, "The mission does not exist.");
        await uow.Geofences.AddAsync(geofence, cancellationToken).ConfigureAwait(false);
        await AuditAsync(uow, actor.UserId, FlightEventTypes.GeofenceCreated, geofence, now, cancellationToken).ConfigureAwait(false);
        await uow.CommitAsync(cancellationToken).ConfigureAwait(false);
        return new GeofenceSaveResult(geofence, []);
    }

    public async Task<GeofenceSaveResult> UpdateAsync(Guid geofenceId, GeofenceInput input, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(input);
        var actor = await authorization.RequireAsync(Permission.EditMissions, cancellationToken).ConfigureAwait(false);
        var now = timeProvider.GetUtcNow();
        await using var uow = await unitOfWorkFactory.BeginAsync(cancellationToken).ConfigureAwait(false);
        var geofence = await uow.Geofences.GetByIdAsync(geofenceId, cancellationToken).ConfigureAwait(false)
            ?? throw new PersistenceException(PersistenceErrorKind.NotFound, "The geofence does not exist.");
        try
        {
            geofence.Update(input.Name, input.ZoneType, input.Exterior, input.Holes, input.Source, now);
        }
        catch (DomainValidationException ex)
        {
            return await RejectAsync(actor.UserId, geofence.MissionId, [ex.Message], now, cancellationToken).ConfigureAwait(false);
        }

        var problems = geometry.ValidatePolygon(geofence.Exterior, geofence.Holes);
        if (problems.Count > 0)
        {
            return await RejectAsync(actor.UserId, geofence.MissionId, problems, now, cancellationToken).ConfigureAwait(false);
        }

        await uow.Geofences.UpdateAsync(geofence, cancellationToken).ConfigureAwait(false);
        await AuditAsync(uow, actor.UserId, FlightEventTypes.GeofenceUpdated, geofence, now, cancellationToken).ConfigureAwait(false);
        await uow.CommitAsync(cancellationToken).ConfigureAwait(false);
        return new GeofenceSaveResult(geofence, []);
    }

    public async Task DeleteAsync(Guid geofenceId, CancellationToken cancellationToken)
    {
        var actor = await authorization.RequireAsync(Permission.EditMissions, cancellationToken).ConfigureAwait(false);
        var now = timeProvider.GetUtcNow();
        await using var uow = await unitOfWorkFactory.BeginAsync(cancellationToken).ConfigureAwait(false);
        var geofence = await uow.Geofences.GetByIdAsync(geofenceId, cancellationToken).ConfigureAwait(false)
            ?? throw new PersistenceException(PersistenceErrorKind.NotFound, "The geofence does not exist.");
        await uow.Geofences.DeleteAsync(geofenceId, cancellationToken).ConfigureAwait(false);
        await AuditAsync(uow, actor.UserId, FlightEventTypes.GeofenceDeleted, geofence, now, cancellationToken).ConfigureAwait(false);
        await uow.CommitAsync(cancellationToken).ConfigureAwait(false);
    }

    /// <summary>Where a point lies relative to a geofence (GEO-003).</summary>
    public PointLocation Locate(GeoCoordinate point, Geofence geofence) => geometry.Locate(point, geofence);

    private async Task<GeofenceSaveResult> RejectAsync(Guid userId, Guid missionId, IReadOnlyList<string> errors, DateTimeOffset now, CancellationToken cancellationToken)
    {
        await using var uow = await unitOfWorkFactory.BeginAsync(cancellationToken).ConfigureAwait(false);
        await uow.AuditEvents.AppendAsync(
            AuditEvent.Create(Guid.NewGuid(), userId, FlightEventTypes.GeofenceRejected, "mission", missionId.ToString(), now, AuditDetails.Of(("errors", errors.Count))),
            cancellationToken).ConfigureAwait(false);
        await uow.CommitAsync(cancellationToken).ConfigureAwait(false);
        return new GeofenceSaveResult(null, errors);
    }

    private static Task AuditAsync(IUnitOfWork uow, Guid userId, string eventType, Geofence g, DateTimeOffset now, CancellationToken cancellationToken) =>
        uow.AuditEvents.AppendAsync(
            AuditEvent.Create(Guid.NewGuid(), userId, eventType, "geofence", g.Id.ToString(), now, AuditDetails.Of(("missionId", g.MissionId), ("version", g.Version), ("zone", g.ZoneType.ToString()))),
            cancellationToken);
}

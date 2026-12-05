using TrigunAeroOS.Application.Abstractions.Persistence;
using TrigunAeroOS.Application.Missions;
using TrigunAeroOS.Application.Security;
using TrigunAeroOS.Domain.Audit;
using TrigunAeroOS.Domain.Security;
using TrigunAeroOS.Domain.Vehicles;

namespace TrigunAeroOS.Application.Vehicles;

/// <summary>Vehicle profile use cases (VEH-001, MIS-005). A profile is configuration, not proof of a vehicle's state.</summary>
public sealed class VehicleService(IUnitOfWorkFactory unitOfWorkFactory, AuthorizationService authorization, TimeProvider timeProvider)
{
    public async Task<IReadOnlyList<VehicleProfile>> ListAsync(PageRequest page, CancellationToken cancellationToken)
    {
        await authorization.RequireAsync(Permission.ViewVehicles, cancellationToken).ConfigureAwait(false);
        await using var uow = await unitOfWorkFactory.BeginAsync(cancellationToken).ConfigureAwait(false);
        return await uow.Vehicles.ListAsync(page, cancellationToken).ConfigureAwait(false);
    }

    public async Task<VehicleProfile?> GetAsync(Guid id, CancellationToken cancellationToken)
    {
        await authorization.RequireAsync(Permission.ViewVehicles, cancellationToken).ConfigureAwait(false);
        await using var uow = await unitOfWorkFactory.BeginAsync(cancellationToken).ConfigureAwait(false);
        return await uow.Vehicles.GetByIdAsync(id, cancellationToken).ConfigureAwait(false);
    }

    public async Task<Guid> CreateAsync(string name, string vehicleType, string? protocolProfile, VehicleLimits? limits, CancellationToken cancellationToken)
    {
        var actor = await authorization.RequireAsync(Permission.ManageVehicles, cancellationToken).ConfigureAwait(false);
        var now = timeProvider.GetUtcNow();
        var vehicle = VehicleProfile.Create(Guid.NewGuid(), name, vehicleType, protocolProfile, now);
        if (limits is not null)
        {
            vehicle.SetLimits(limits, now);
        }

        await using var uow = await unitOfWorkFactory.BeginAsync(cancellationToken).ConfigureAwait(false);
        await uow.Vehicles.AddAsync(vehicle, cancellationToken).ConfigureAwait(false);
        await AuditAsync(uow, actor, MissionEventTypes.VehicleCreated, vehicle.Id, now, cancellationToken).ConfigureAwait(false);
        await uow.CommitAsync(cancellationToken).ConfigureAwait(false);
        return vehicle.Id;
    }

    public async Task UpdateAsync(Guid id, string name, string vehicleType, string? protocolProfile, CancellationToken cancellationToken)
    {
        var actor = await authorization.RequireAsync(Permission.ManageVehicles, cancellationToken).ConfigureAwait(false);
        var now = timeProvider.GetUtcNow();
        await using var uow = await unitOfWorkFactory.BeginAsync(cancellationToken).ConfigureAwait(false);
        var vehicle = await RequireAsync(uow, id, cancellationToken).ConfigureAwait(false);
        vehicle.Update(name, vehicleType, protocolProfile, now);
        await uow.Vehicles.UpdateAsync(vehicle, cancellationToken).ConfigureAwait(false);
        await AuditAsync(uow, actor, MissionEventTypes.VehicleUpdated, vehicle.Id, now, cancellationToken).ConfigureAwait(false);
        await uow.CommitAsync(cancellationToken).ConfigureAwait(false);
    }

    /// <summary>Records documented limits. Missions using this vehicle stop being ready until validated again.</summary>
    public async Task SetLimitsAsync(Guid id, VehicleLimits limits, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(limits);
        var actor = await authorization.RequireAsync(Permission.ManageVehicles, cancellationToken).ConfigureAwait(false);
        var now = timeProvider.GetUtcNow();
        await using var uow = await unitOfWorkFactory.BeginAsync(cancellationToken).ConfigureAwait(false);
        var vehicle = await RequireAsync(uow, id, cancellationToken).ConfigureAwait(false);
        vehicle.SetLimits(limits, now);
        await uow.Vehicles.UpdateAsync(vehicle, cancellationToken).ConfigureAwait(false);
        await AuditAsync(uow, actor, MissionEventTypes.VehicleLimitsChanged, vehicle.Id, now, cancellationToken, ("source", limits.Source)).ConfigureAwait(false);
        await uow.CommitAsync(cancellationToken).ConfigureAwait(false);
    }

    private static async Task<VehicleProfile> RequireAsync(IUnitOfWork uow, Guid id, CancellationToken cancellationToken) =>
        await uow.Vehicles.GetByIdAsync(id, cancellationToken).ConfigureAwait(false)
        ?? throw new PersistenceException(PersistenceErrorKind.NotFound, "The vehicle profile does not exist.");

    private static Task AuditAsync(IUnitOfWork uow, AuthorizedUser actor, string eventType, Guid vehicleId, DateTimeOffset now, CancellationToken cancellationToken, params (string Key, object? Value)[] details) =>
        uow.AuditEvents.AppendAsync(
            AuditEvent.Create(Guid.NewGuid(), actor.UserId, eventType, "vehicle", vehicleId.ToString(), now, details.Length == 0 ? null : AuditDetails.Of(details)),
            cancellationToken);
}

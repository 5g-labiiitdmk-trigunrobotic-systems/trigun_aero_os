namespace TrigunAeroOS.Application.Abstractions.Persistence;

/// <summary>
/// One database transaction. Every repository obtained from it shares the transaction, so a
/// mission change and its audit event commit together or not at all.
/// Disposing without <see cref="CommitAsync"/> rolls everything back.
/// </summary>
public interface IUnitOfWork : IAsyncDisposable
{
    IUserRepository Users { get; }

    IUserCredentialRepository Credentials { get; }

    IUserSessionRepository Sessions { get; }

    IVehicleProfileRepository Vehicles { get; }

    IMissionRepository Missions { get; }

    IMissionValidationRepository MissionValidations { get; }

    IMapLayerRepository MapLayers { get; }

    IFlightSessionRepository FlightSessions { get; }

    IFlightRecordRepository FlightRecords { get; }

    IGeofenceRepository Geofences { get; }

    IMediaFileRepository MediaFiles { get; }

    IAuditEventRepository AuditEvents { get; }

    Task CommitAsync(CancellationToken cancellationToken);
}

/// <summary>Starts units of work. Application services own transaction boundaries (blueprint 5.2).</summary>
public interface IUnitOfWorkFactory
{
    Task<IUnitOfWork> BeginAsync(CancellationToken cancellationToken);
}

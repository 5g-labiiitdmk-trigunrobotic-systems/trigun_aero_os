using Microsoft.Data.Sqlite;
using TrigunAeroOS.Application.Abstractions.Persistence;
using TrigunAeroOS.Infrastructure.Persistence.Repositories;

namespace TrigunAeroOS.Infrastructure.Persistence.Sqlite;

/// <summary>
/// One connection and one write transaction (<c>BEGIN IMMEDIATE</c>), shared by all repositories.
/// Taking the write lock up front means two writers queue on the busy timeout instead of
/// failing halfway through with a lock-upgrade error.
/// </summary>
internal sealed class SqliteUnitOfWork : IUnitOfWork
{
    private readonly SqliteConnection _connection;
    private readonly SqliteTransaction _transaction;
    private bool _completed;

    private SqliteUnitOfWork(SqliteConnection connection, SqliteTransaction transaction)
    {
        _connection = connection;
        _transaction = transaction;
        Users = new SqliteUserRepository(connection, transaction);
        Vehicles = new SqliteVehicleProfileRepository(connection, transaction);
        Missions = new SqliteMissionRepository(connection, transaction);
        FlightSessions = new SqliteFlightSessionRepository(connection, transaction);
        AuditEvents = new SqliteAuditEventRepository(connection, transaction);
        Credentials = new SqliteUserCredentialRepository(connection, transaction);
        Sessions = new SqliteUserSessionRepository(connection, transaction);
        MissionValidations = new SqliteMissionValidationRepository(connection, transaction);
        MapLayers = new SqliteMapLayerRepository(connection, transaction);
        FlightRecords = new SqliteFlightRecordRepository(connection, transaction);
        Geofences = new SqliteGeofenceRepository(connection, transaction);
        MediaFiles = new SqliteMediaFileRepository(connection, transaction);
    }

    public IUserRepository Users { get; }

    public IVehicleProfileRepository Vehicles { get; }

    public IMissionRepository Missions { get; }

    public IFlightSessionRepository FlightSessions { get; }

    public IAuditEventRepository AuditEvents { get; }

    public IUserCredentialRepository Credentials { get; }

    public IUserSessionRepository Sessions { get; }

    public IMissionValidationRepository MissionValidations { get; }

    public IMapLayerRepository MapLayers { get; }

    public IFlightRecordRepository FlightRecords { get; }

    public IGeofenceRepository Geofences { get; }

    public IMediaFileRepository MediaFiles { get; }

    public static async Task<SqliteUnitOfWork> BeginAsync(SqliteConnectionFactory factory, CancellationToken cancellationToken)
    {
        var connection = await factory.OpenAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            // deferred: false => BEGIN IMMEDIATE.
            var transaction = connection.BeginTransaction(deferred: false);
            return new SqliteUnitOfWork(connection, transaction);
        }
        catch (SqliteException ex)
        {
            await connection.DisposeAsync().ConfigureAwait(false);
            throw SqliteErrors.Translate(ex);
        }
    }

    public async Task CommitAsync(CancellationToken cancellationToken)
    {
        ObjectDisposedException.ThrowIf(_completed, this);
        try
        {
            await _transaction.CommitAsync(cancellationToken).ConfigureAwait(false);
            _completed = true;
        }
        catch (SqliteException ex)
        {
            throw SqliteErrors.Translate(ex);
        }
    }

    public async ValueTask DisposeAsync()
    {
        if (!_completed)
        {
            _completed = true;
            try
            {
                await _transaction.RollbackAsync().ConfigureAwait(false);
            }
            catch (SqliteException)
            {
                // The transaction may already be rolled back by SQLite after an error; nothing more to undo.
            }
            catch (InvalidOperationException)
            {
                // Same as above: the transaction is no longer active.
            }
        }

        await _transaction.DisposeAsync().ConfigureAwait(false);
        await _connection.DisposeAsync().ConfigureAwait(false);
    }
}

/// <summary>Creates <see cref="SqliteUnitOfWork"/> instances.</summary>
internal sealed class SqliteUnitOfWorkFactory(SqliteConnectionFactory connectionFactory) : IUnitOfWorkFactory
{
    public async Task<IUnitOfWork> BeginAsync(CancellationToken cancellationToken) =>
        await SqliteUnitOfWork.BeginAsync(connectionFactory, cancellationToken).ConfigureAwait(false);
}

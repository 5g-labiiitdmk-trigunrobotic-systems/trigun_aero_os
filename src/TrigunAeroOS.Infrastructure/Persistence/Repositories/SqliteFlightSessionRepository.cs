using Microsoft.Data.Sqlite;
using TrigunAeroOS.Application.Abstractions.Persistence;
using TrigunAeroOS.Domain.FlightSessions;
using TrigunAeroOS.Infrastructure.Persistence.Sqlite;
using static TrigunAeroOS.Infrastructure.Persistence.Sqlite.SqliteValues;

namespace TrigunAeroOS.Infrastructure.Persistence.Repositories;

internal sealed class SqliteFlightSessionRepository(SqliteConnection connection, SqliteTransaction transaction) : IFlightSessionRepository
{
    private const string SelectColumns = "SELECT id, vehicle_id, operator_user_id, source, status, started_at_utc, ended_at_utc FROM flight_sessions";

    public Task AddAsync(FlightSession session, CancellationToken cancellationToken) =>
        SqliteErrors.TranslateAsync(async () =>
        {
            ArgumentNullException.ThrowIfNull(session);
            await using var command = connection.Command(transaction, """
                INSERT INTO flight_sessions (id, vehicle_id, operator_user_id, source, status, started_at_utc, ended_at_utc)
                VALUES ($id, $vehicle, $operator, $source, $status, $started, $ended);
                """)
                .With("$vehicle", ToText(session.VehicleId))
                .With("$operator", ToText(session.OperatorUserId))
                .With("$source", ToText(session.Source))
                .With("$started", ToText(session.StartedAtUtc));
            Bind(command, session);
            await command.ExecuteNonQueryAsync(cancellationToken).ConfigureAwait(false);
        });

    public Task UpdateAsync(FlightSession session, CancellationToken cancellationToken) =>
        SqliteErrors.TranslateAsync(async () =>
        {
            ArgumentNullException.ThrowIfNull(session);

            // Vehicle, operator, source and start time are fixed when a session is created.
            await using var command = connection.Command(transaction, "UPDATE flight_sessions SET status = $status, ended_at_utc = $ended WHERE id = $id;");
            Bind(command, session);
            if (await command.ExecuteNonQueryAsync(cancellationToken).ConfigureAwait(false) == 0)
            {
                throw new PersistenceException(PersistenceErrorKind.NotFound, "The flight session to update does not exist.");
            }
        });

    public Task<FlightSession?> GetByIdAsync(Guid id, CancellationToken cancellationToken) =>
        SqliteErrors.TranslateAsync(async () =>
        {
            await using var command = connection.Command(transaction, SelectColumns + " WHERE id = $id;").With("$id", ToText(id));
            await using var reader = await command.ExecuteReaderAsync(cancellationToken).ConfigureAwait(false);
            return await reader.ReadAsync(cancellationToken).ConfigureAwait(false) ? Read(reader) : null;
        });

    public Task<IReadOnlyList<FlightSession>> ListByStatusAsync(FlightSessionStatus status, PageRequest page, CancellationToken cancellationToken) =>
        QueryAsync(
            SelectColumns + " WHERE status = $status ORDER BY started_at_utc, id LIMIT $limit OFFSET $offset;",
            c => c.With("$status", ToText(status)),
            page,
            cancellationToken);

    public Task<IReadOnlyList<FlightSession>> ListAsync(PageRequest page, CancellationToken cancellationToken) =>
        QueryAsync(SelectColumns + " ORDER BY started_at_utc DESC, id LIMIT $limit OFFSET $offset;", _ => { }, page, cancellationToken);

    private Task<IReadOnlyList<FlightSession>> QueryAsync(string sql, Action<SqliteCommand> bind, PageRequest page, CancellationToken cancellationToken) =>
        SqliteErrors.TranslateAsync<IReadOnlyList<FlightSession>>(async () =>
        {
            await using var command = connection.Command(transaction, sql).With("$limit", page.Limit).With("$offset", page.Offset);
            bind(command);
            await using var reader = await command.ExecuteReaderAsync(cancellationToken).ConfigureAwait(false);
            var list = new List<FlightSession>();
            while (await reader.ReadAsync(cancellationToken).ConfigureAwait(false))
            {
                list.Add(Read(reader));
            }

            return list;
        });

    private static void Bind(SqliteCommand command, FlightSession s) =>
        command.With("$id", ToText(s.Id)).With("$status", ToText(s.Status)).With("$ended", ToDb(s.EndedAtUtc));

    private static FlightSession Read(SqliteDataReader r) =>
        FlightSession.Rehydrate(
            ReadGuid(r, 0),
            ReadGuid(r, 1),
            ReadGuid(r, 2),
            ReadEnum<FlightSessionSource>(r, 3),
            ReadEnum<FlightSessionStatus>(r, 4),
            ReadTimestamp(r, 5),
            ReadNullableTimestamp(r, 6));
}

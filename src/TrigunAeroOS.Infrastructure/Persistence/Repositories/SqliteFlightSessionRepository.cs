using Microsoft.Data.Sqlite;
using TrigunAeroOS.Application.Abstractions.Persistence;
using TrigunAeroOS.Domain.FlightSessions;
using TrigunAeroOS.Infrastructure.Persistence.Sqlite;
using static TrigunAeroOS.Infrastructure.Persistence.Sqlite.SqliteValues;

namespace TrigunAeroOS.Infrastructure.Persistence.Repositories;

internal sealed class SqliteFlightSessionRepository(SqliteConnection connection, SqliteTransaction transaction) : IFlightSessionRepository
{
    private const string SelectColumns = "SELECT id, vehicle_id, operator_user_id, source, status, started_at_utc, ended_at_utc, record_count, dropped_record_count, end_reason FROM flight_sessions";

    public Task AddAsync(FlightSession session, CancellationToken cancellationToken) =>
        SqliteErrors.TranslateAsync(async () =>
        {
            ArgumentNullException.ThrowIfNull(session);
            await using var command = connection.Command(transaction, """
                INSERT INTO flight_sessions (id, vehicle_id, operator_user_id, source, status, started_at_utc, ended_at_utc, record_count, dropped_record_count, end_reason)
                VALUES ($id, $vehicle, $operator, $source, $status, $started, $ended, $records, $dropped, $reason);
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
            await using var command = connection.Command(transaction, "UPDATE flight_sessions SET status = $status, ended_at_utc = $ended, record_count = $records, dropped_record_count = $dropped, end_reason = $reason WHERE id = $id;");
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

    public Task<IReadOnlyList<FlightSession>> SearchAsync(FlightSessionQuery query, PageRequest page, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(query);
        query.Validate();

        // One fixed statement; an unset filter is passed as NULL and switches its condition off.
        return QueryAsync(
            SelectColumns + """
                 WHERE ($vehicle IS NULL OR vehicle_id = $vehicle)
                   AND ($status IS NULL OR status = $status)
                   AND ($source IS NULL OR source = $source)
                   AND ($from IS NULL OR started_at_utc >= $from)
                   AND ($to IS NULL OR started_at_utc < $to)
                 ORDER BY started_at_utc DESC, id
                 LIMIT $limit OFFSET $offset;
                """,
            c => c.With("$vehicle", ToDb(query.VehicleId))
                .With("$status", query.Status is { } st ? ToText(st) : DBNull.Value)
                .With("$source", query.Source is { } so ? ToText(so) : DBNull.Value)
                .With("$from", ToDb(query.StartedFromUtc))
                .With("$to", ToDb(query.StartedToUtc)),
            page,
            cancellationToken);
    }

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
        command.With("$id", ToText(s.Id)).With("$status", ToText(s.Status)).With("$ended", ToDb(s.EndedAtUtc))
            .With("$records", s.RecordCount).With("$dropped", s.DroppedRecordCount).With("$reason", ToDb(s.EndReason));

    private static FlightSession Read(SqliteDataReader r) =>
        FlightSession.Rehydrate(
            ReadGuid(r, 0),
            ReadGuid(r, 1),
            ReadGuid(r, 2),
            ReadEnum<FlightSessionSource>(r, 3),
            ReadEnum<FlightSessionStatus>(r, 4),
            ReadTimestamp(r, 5),
            ReadNullableTimestamp(r, 6),
            r.GetInt64(7),
            r.GetInt64(8),
            ReadNullableString(r, 9));
}

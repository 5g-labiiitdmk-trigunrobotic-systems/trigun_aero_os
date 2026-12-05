using Microsoft.Data.Sqlite;
using TrigunAeroOS.Application.Abstractions.Persistence;
using TrigunAeroOS.Domain.Security;
using TrigunAeroOS.Infrastructure.Persistence.Sqlite;
using static TrigunAeroOS.Infrastructure.Persistence.Sqlite.SqliteValues;

namespace TrigunAeroOS.Infrastructure.Persistence.Repositories;

internal sealed class SqliteUserSessionRepository(SqliteConnection connection, SqliteTransaction transaction) : IUserSessionRepository
{
    private const string SelectColumns = """
        SELECT id, user_id, created_at_utc, last_activity_utc, absolute_expiry_utc, idle_timeout_seconds, is_locked, ended_at_utc, end_reason
        FROM user_sessions
        """;

    public Task AddAsync(UserSession session, CancellationToken cancellationToken) =>
        SqliteErrors.TranslateAsync(async () =>
        {
            ArgumentNullException.ThrowIfNull(session);
            await using var command = connection.Command(transaction, """
                INSERT INTO user_sessions (id, user_id, created_at_utc, last_activity_utc, absolute_expiry_utc, idle_timeout_seconds, is_locked, ended_at_utc, end_reason)
                VALUES ($id, $user_id, $created, $last_activity, $absolute_expiry, $idle_seconds, $is_locked, $ended, $end_reason);
                """);
            Bind(command, session);
            command.With("$user_id", ToText(session.UserId))
                .With("$created", ToText(session.CreatedAtUtc))
                .With("$absolute_expiry", ToText(session.AbsoluteExpiryUtc))
                .With("$idle_seconds", checked((long)session.IdleTimeout.TotalSeconds));
            await command.ExecuteNonQueryAsync(cancellationToken).ConfigureAwait(false);
        });

    public Task UpdateAsync(UserSession session, CancellationToken cancellationToken) =>
        SqliteErrors.TranslateAsync(async () =>
        {
            ArgumentNullException.ThrowIfNull(session);

            // Owner, creation time, expiry and idle timeout are fixed when the session starts.
            await using var command = connection.Command(transaction, """
                UPDATE user_sessions
                SET last_activity_utc = $last_activity, is_locked = $is_locked, ended_at_utc = $ended, end_reason = $end_reason
                WHERE id = $id;
                """);
            Bind(command, session);
            if (await command.ExecuteNonQueryAsync(cancellationToken).ConfigureAwait(false) == 0)
            {
                throw new PersistenceException(PersistenceErrorKind.NotFound, "The session to update does not exist.");
            }
        });

    public Task<UserSession?> GetByIdAsync(Guid id, CancellationToken cancellationToken) =>
        SqliteErrors.TranslateAsync(async () =>
        {
            await using var command = connection.Command(transaction, SelectColumns + " WHERE id = $id;").With("$id", ToText(id));
            await using var reader = await command.ExecuteReaderAsync(cancellationToken).ConfigureAwait(false);
            return await reader.ReadAsync(cancellationToken).ConfigureAwait(false) ? Read(reader) : null;
        });

    public Task<IReadOnlyList<UserSession>> ListOpenAsync(Guid? userId, CancellationToken cancellationToken) =>
        SqliteErrors.TranslateAsync<IReadOnlyList<UserSession>>(async () =>
        {
            await using var command = connection.Command(transaction, SelectColumns + """
                 WHERE ended_at_utc IS NULL AND ($user_id IS NULL OR user_id = $user_id)
                ORDER BY created_at_utc, id;
                """).With("$user_id", ToDb(userId));
            await using var reader = await command.ExecuteReaderAsync(cancellationToken).ConfigureAwait(false);
            var sessions = new List<UserSession>();
            while (await reader.ReadAsync(cancellationToken).ConfigureAwait(false))
            {
                sessions.Add(Read(reader));
            }

            return sessions;
        });

    private static void Bind(SqliteCommand command, UserSession session) =>
        command.With("$id", ToText(session.Id))
            .With("$last_activity", ToText(session.LastActivityUtc))
            .With("$is_locked", session.IsLocked ? 1 : 0)
            .With("$ended", ToDb(session.EndedAtUtc))
            .With("$end_reason", ToText(session.EndReason));

    private static UserSession Read(SqliteDataReader r) =>
        UserSession.Rehydrate(
            ReadGuid(r, 0),
            ReadGuid(r, 1),
            ReadTimestamp(r, 2),
            ReadTimestamp(r, 3),
            ReadTimestamp(r, 4),
            TimeSpan.FromSeconds(r.GetInt64(5)),
            r.GetInt64(6) == 1,
            ReadNullableTimestamp(r, 7),
            ReadEnum<SessionEndReason>(r, 8));
}

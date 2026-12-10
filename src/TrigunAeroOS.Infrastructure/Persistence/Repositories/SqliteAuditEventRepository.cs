using Microsoft.Data.Sqlite;
using TrigunAeroOS.Application.Abstractions.Persistence;
using TrigunAeroOS.Domain.Audit;
using TrigunAeroOS.Infrastructure.Persistence.Sqlite;
using static TrigunAeroOS.Infrastructure.Persistence.Sqlite.SqliteValues;

namespace TrigunAeroOS.Infrastructure.Persistence.Repositories;

/// <summary>Append-only. Database triggers also refuse UPDATE and DELETE on this table.</summary>
internal sealed class SqliteAuditEventRepository(SqliteConnection connection, SqliteTransaction transaction) : IAuditEventRepository
{
    public Task AppendAsync(AuditEvent auditEvent, CancellationToken cancellationToken) =>
        SqliteErrors.TranslateAsync(async () =>
        {
            ArgumentNullException.ThrowIfNull(auditEvent);
            await using var command = connection.Command(transaction, """
                INSERT INTO audit_events (id, user_id, event_type, entity_type, entity_id, occurred_at_utc, details_json)
                VALUES ($id, $user, $type, $entity_type, $entity_id, $occurred, $details);
                """)
                .With("$id", ToText(auditEvent.Id))
                .With("$user", ToDb(auditEvent.UserId))
                .With("$type", auditEvent.EventType)
                .With("$entity_type", ToDb(auditEvent.EntityType))
                .With("$entity_id", ToDb(auditEvent.EntityId))
                .With("$occurred", ToText(auditEvent.OccurredAtUtc))
                .With("$details", ToDb(auditEvent.DetailsJson));
            await command.ExecuteNonQueryAsync(cancellationToken).ConfigureAwait(false);
        });

    public Task<IReadOnlyList<AuditEvent>> ListAsync(DateTimeOffset fromUtc, DateTimeOffset toUtc, PageRequest page, CancellationToken cancellationToken) =>
        SqliteErrors.TranslateAsync<IReadOnlyList<AuditEvent>>(async () =>
        {
            await using var command = connection.Command(transaction, """
                SELECT id, user_id, event_type, entity_type, entity_id, occurred_at_utc, details_json
                FROM audit_events
                WHERE occurred_at_utc >= $from AND occurred_at_utc < $to
                ORDER BY occurred_at_utc, id
                LIMIT $limit OFFSET $offset;
                """)
                .With("$from", ToText(fromUtc))
                .With("$to", ToText(toUtc))
                .With("$limit", page.Limit)
                .With("$offset", page.Offset);

            return await ReadAllAsync(command, cancellationToken).ConfigureAwait(false);
        });

    public Task<IReadOnlyList<AuditEvent>> SearchAsync(AuditQuery query, PageRequest page, CancellationToken cancellationToken) =>
        SqliteErrors.TranslateAsync<IReadOnlyList<AuditEvent>>(async () =>
        {
            ArgumentNullException.ThrowIfNull(query);
            query.Validate();

            // The prefix is matched with substr, not LIKE, so '%' and '_' in user input are plain text.
            await using var command = connection.Command(transaction, """
                SELECT id, user_id, event_type, entity_type, entity_id, occurred_at_utc, details_json
                FROM audit_events
                WHERE occurred_at_utc >= $from AND occurred_at_utc < $to
                  AND ($prefix IS NULL OR substr(event_type, 1, length($prefix)) = $prefix)
                  AND ($user IS NULL OR user_id = $user)
                  AND ($entity_type IS NULL OR entity_type = $entity_type)
                  AND ($entity_id IS NULL OR entity_id = $entity_id)
                ORDER BY occurred_at_utc, id
                LIMIT $limit OFFSET $offset;
                """)
                .With("$from", ToText(query.FromUtc))
                .With("$to", ToText(query.ToUtc))
                .With("$prefix", ToDb(query.EventTypePrefix))
                .With("$user", ToDb(query.UserId))
                .With("$entity_type", ToDb(query.EntityType))
                .With("$entity_id", ToDb(query.EntityId))
                .With("$limit", page.Limit)
                .With("$offset", page.Offset);
            return await ReadAllAsync(command, cancellationToken).ConfigureAwait(false);
        });

    private static async Task<IReadOnlyList<AuditEvent>> ReadAllAsync(SqliteCommand command, CancellationToken cancellationToken)
    {
        await using var reader = await command.ExecuteReaderAsync(cancellationToken).ConfigureAwait(false);
        var list = new List<AuditEvent>();
        while (await reader.ReadAsync(cancellationToken).ConfigureAwait(false))
        {
            list.Add(AuditEvent.Create(
                ReadGuid(reader, 0),
                ReadNullableGuid(reader, 1),
                reader.GetString(2),
                ReadNullableString(reader, 3),
                ReadNullableString(reader, 4),
                ReadTimestamp(reader, 5),
                ReadNullableString(reader, 6)));
        }

        return list;
    }
}

using Microsoft.Data.Sqlite;
using TrigunAeroOS.Application.Abstractions.Persistence;
using TrigunAeroOS.Domain.Media;
using TrigunAeroOS.Infrastructure.Persistence.Sqlite;
using static TrigunAeroOS.Infrastructure.Persistence.Sqlite.SqliteValues;

namespace TrigunAeroOS.Infrastructure.Persistence.Repositories;

internal sealed class SqliteMediaFileRepository(SqliteConnection connection, SqliteTransaction transaction) : IMediaFileRepository
{
    public Task AddAsync(MediaFile media, CancellationToken cancellationToken) =>
        SqliteErrors.TranslateAsync(async () =>
        {
            ArgumentNullException.ThrowIfNull(media);
            await using var command = connection.Command(transaction, """
                INSERT INTO media_files (id, session_id, media_type, relative_path, size_bytes, sha256, registered_by_user_id, created_at_utc)
                VALUES ($id, $session, $type, $path, $size, $sha, $by, $created);
                """)
                .With("$id", ToText(media.Id))
                .With("$session", ToText(media.SessionId))
                .With("$type", ToText(media.MediaType))
                .With("$path", media.RelativePath)
                .With("$size", media.SizeBytes)
                .With("$sha", media.Sha256)
                .With("$by", ToText(media.RegisteredByUserId))
                .With("$created", ToText(media.CreatedAtUtc));
            await command.ExecuteNonQueryAsync(cancellationToken).ConfigureAwait(false);
        });

    public Task<IReadOnlyList<MediaFile>> ListBySessionAsync(Guid sessionId, CancellationToken cancellationToken) =>
        SqliteErrors.TranslateAsync<IReadOnlyList<MediaFile>>(async () =>
        {
            await using var command = connection.Command(transaction, """
                SELECT id, session_id, media_type, relative_path, size_bytes, sha256, registered_by_user_id, created_at_utc
                FROM media_files WHERE session_id = $session ORDER BY created_at_utc, id;
                """).With("$session", ToText(sessionId));
            await using var reader = await command.ExecuteReaderAsync(cancellationToken).ConfigureAwait(false);
            var list = new List<MediaFile>();
            while (await reader.ReadAsync(cancellationToken).ConfigureAwait(false))
            {
                list.Add(MediaFile.Create(
                    ReadGuid(reader, 0),
                    ReadGuid(reader, 1),
                    ReadEnum<MediaType>(reader, 2),
                    reader.GetString(3),
                    reader.GetInt64(4),
                    reader.GetString(5),
                    ReadGuid(reader, 6),
                    ReadTimestamp(reader, 7)));
            }

            return list;
        });
}

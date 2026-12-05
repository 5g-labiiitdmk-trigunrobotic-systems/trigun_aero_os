using Microsoft.Data.Sqlite;
using TrigunAeroOS.Application.Abstractions.Persistence;
using TrigunAeroOS.Domain.Common;
using TrigunAeroOS.Domain.Maps;
using TrigunAeroOS.Infrastructure.Persistence.Sqlite;
using static TrigunAeroOS.Infrastructure.Persistence.Sqlite.SqliteValues;

namespace TrigunAeroOS.Infrastructure.Persistence.Repositories;

internal sealed class SqliteMapLayerRepository(SqliteConnection connection, SqliteTransaction transaction) : IMapLayerRepository
{
    private const string SelectColumns = """
        SELECT id, name, format, crs, stored_file_name, original_file_name, size_bytes, sha256, feature_count,
               west, south, east, north, geometry_types, imported_by_user_id, imported_at_utc
        FROM map_layers
        """;

    public Task AddAsync(MapLayer layer, CancellationToken cancellationToken) =>
        SqliteErrors.TranslateAsync(async () =>
        {
            ArgumentNullException.ThrowIfNull(layer);
            await using var command = connection.Command(transaction, """
                INSERT INTO map_layers (id, name, format, crs, stored_file_name, original_file_name, size_bytes, sha256, feature_count,
                                        west, south, east, north, geometry_types, imported_by_user_id, imported_at_utc)
                VALUES ($id, $name, $format, $crs, $stored, $original, $size, $sha, $features, $west, $south, $east, $north, $types, $user, $at);
                """)
                .With("$id", ToText(layer.Id))
                .With("$name", layer.Name)
                .With("$format", ToText(layer.Format))
                .With("$crs", layer.Crs)
                .With("$stored", layer.StoredFileName)
                .With("$original", layer.OriginalFileName)
                .With("$size", layer.SizeBytes)
                .With("$sha", layer.Sha256)
                .With("$features", layer.FeatureCount)
                .With("$west", ToDb(layer.Bounds?.West))
                .With("$south", ToDb(layer.Bounds?.South))
                .With("$east", ToDb(layer.Bounds?.East))
                .With("$north", ToDb(layer.Bounds?.North))
                .With("$types", layer.GeometryTypes)
                .With("$user", ToText(layer.ImportedByUserId))
                .With("$at", ToText(layer.ImportedAtUtc));
            await command.ExecuteNonQueryAsync(cancellationToken).ConfigureAwait(false);
        });

    public Task<MapLayer?> GetByIdAsync(Guid id, CancellationToken cancellationToken) =>
        SqliteErrors.TranslateAsync(async () =>
        {
            await using var command = connection.Command(transaction, SelectColumns + " WHERE id = $id;").With("$id", ToText(id));
            await using var reader = await command.ExecuteReaderAsync(cancellationToken).ConfigureAwait(false);
            return await reader.ReadAsync(cancellationToken).ConfigureAwait(false) ? Read(reader) : null;
        });

    public Task<IReadOnlyList<MapLayer>> ListAsync(PageRequest page, CancellationToken cancellationToken) =>
        SqliteErrors.TranslateAsync<IReadOnlyList<MapLayer>>(async () =>
        {
            await using var command = connection.Command(transaction, SelectColumns + " ORDER BY imported_at_utc DESC, id LIMIT $limit OFFSET $offset;")
                .With("$limit", page.Limit).With("$offset", page.Offset);
            await using var reader = await command.ExecuteReaderAsync(cancellationToken).ConfigureAwait(false);
            var list = new List<MapLayer>();
            while (await reader.ReadAsync(cancellationToken).ConfigureAwait(false))
            {
                list.Add(Read(reader));
            }

            return list;
        });

    private static MapLayer Read(SqliteDataReader r)
    {
        try
        {
            GeoBounds? bounds = r.IsDBNull(9) ? null : new GeoBounds(r.GetDouble(9), r.GetDouble(10), r.GetDouble(11), r.GetDouble(12));
            return MapLayer.Create(
                ReadGuid(r, 0), r.GetString(1), ReadEnum<MapLayerFormat>(r, 2), r.GetString(3), r.GetString(4), r.GetString(5),
                r.GetInt64(6), r.GetString(7), checked((int)r.GetInt64(8)), bounds, r.GetString(13), ReadGuid(r, 14), ReadTimestamp(r, 15));
        }
        catch (DomainValidationException)
        {
            throw new PersistenceException(PersistenceErrorKind.Corrupt, "Stored map layer data could not be read.");
        }
    }
}

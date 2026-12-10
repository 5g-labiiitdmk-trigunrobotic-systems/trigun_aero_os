using System.Text.Json;
using Microsoft.Data.Sqlite;
using TrigunAeroOS.Application.Abstractions.Persistence;
using TrigunAeroOS.Domain.Common;
using TrigunAeroOS.Domain.Geofences;
using TrigunAeroOS.Infrastructure.Persistence.Sqlite;
using static TrigunAeroOS.Infrastructure.Persistence.Sqlite.SqliteValues;

namespace TrigunAeroOS.Infrastructure.Persistence.Repositories;

/// <summary>
/// Geofences. Geometry is stored as <c>{"exterior":[[lon,lat],...],"holes":[[[lon,lat],...]]}</c>,
/// in GeoJSON coordinate order (longitude first), so the axis order is explicit (blueprint 7.5).
/// </summary>
internal sealed class SqliteGeofenceRepository(SqliteConnection connection, SqliteTransaction transaction) : IGeofenceRepository
{
    private const string SelectColumns = "SELECT id, mission_id, name, zone_type, geometry_json, source, version, created_by_user_id, created_at_utc, updated_at_utc FROM geofences";

    public Task AddAsync(Geofence geofence, CancellationToken cancellationToken) =>
        SqliteErrors.TranslateAsync(async () =>
        {
            ArgumentNullException.ThrowIfNull(geofence);
            await using var command = connection.Command(transaction, """
                INSERT INTO geofences (id, mission_id, name, zone_type, geometry_json, geometry_crs, source, version, created_by_user_id, created_at_utc, updated_at_utc)
                VALUES ($id, $mission, $name, $zone, $geometry, $crs, $source, $version, $by, $created, $updated);
                """)
                .With("$mission", ToText(geofence.MissionId))
                .With("$crs", Geofence.Crs)
                .With("$by", ToText(geofence.CreatedByUserId))
                .With("$created", ToText(geofence.CreatedAtUtc));
            Bind(command, geofence);
            await command.ExecuteNonQueryAsync(cancellationToken).ConfigureAwait(false);
        });

    public Task UpdateAsync(Geofence geofence, CancellationToken cancellationToken) =>
        SqliteErrors.TranslateAsync(async () =>
        {
            ArgumentNullException.ThrowIfNull(geofence);
            await using var command = connection.Command(transaction, """
                UPDATE geofences SET name = $name, zone_type = $zone, geometry_json = $geometry, source = $source, version = $version, updated_at_utc = $updated
                WHERE id = $id AND version = $version - 1;
                """);
            Bind(command, geofence);
            if (await command.ExecuteNonQueryAsync(cancellationToken).ConfigureAwait(false) == 0)
            {
                // Either it was deleted or someone else saved a newer version first.
                throw new PersistenceException(PersistenceErrorKind.NotFound, "The geofence does not exist or was changed by someone else.");
            }
        });

    public Task DeleteAsync(Guid id, CancellationToken cancellationToken) =>
        SqliteErrors.TranslateAsync(async () =>
        {
            await using var command = connection.Command(transaction, "DELETE FROM geofences WHERE id = $id;").With("$id", ToText(id));
            if (await command.ExecuteNonQueryAsync(cancellationToken).ConfigureAwait(false) == 0)
            {
                throw new PersistenceException(PersistenceErrorKind.NotFound, "The geofence does not exist.");
            }
        });

    public Task<Geofence?> GetByIdAsync(Guid id, CancellationToken cancellationToken) =>
        SqliteErrors.TranslateAsync(async () =>
        {
            var list = await QueryAsync(SelectColumns + " WHERE id = $id;", c => c.With("$id", ToText(id)), cancellationToken).ConfigureAwait(false);
            return list.Count == 0 ? null : list[0];
        });

    public Task<IReadOnlyList<Geofence>> ListByMissionAsync(Guid missionId, CancellationToken cancellationToken) =>
        SqliteErrors.TranslateAsync(() => QueryAsync(SelectColumns + " WHERE mission_id = $mission ORDER BY created_at_utc, id;", c => c.With("$mission", ToText(missionId)), cancellationToken));

    private async Task<IReadOnlyList<Geofence>> QueryAsync(string sql, Action<SqliteCommand> bind, CancellationToken cancellationToken)
    {
        await using var command = connection.Command(transaction, sql);
        bind(command);
        await using var reader = await command.ExecuteReaderAsync(cancellationToken).ConfigureAwait(false);
        var list = new List<Geofence>();
        while (await reader.ReadAsync(cancellationToken).ConfigureAwait(false))
        {
            var (exterior, holes) = ReadGeometry(reader.GetString(4));
            list.Add(Geofence.Rehydrate(
                ReadGuid(reader, 0),
                ReadGuid(reader, 1),
                reader.GetString(2),
                ReadEnum<GeofenceZoneType>(reader, 3),
                exterior,
                holes,
                ReadNullableString(reader, 5),
                checked((int)reader.GetInt64(6)),
                ReadGuid(reader, 7),
                ReadTimestamp(reader, 8),
                ReadTimestamp(reader, 9)));
        }

        return list;
    }

    private static void Bind(SqliteCommand command, Geofence g) =>
        command.With("$id", ToText(g.Id))
            .With("$name", g.Name)
            .With("$zone", ToText(g.ZoneType))
            .With("$geometry", WriteGeometry(g))
            .With("$source", ToDb(g.Source))
            .With("$version", g.Version)
            .With("$updated", ToText(g.UpdatedAtUtc));

    internal static string WriteGeometry(Geofence g)
    {
        var doc = new GeometryDocument
        {
            Exterior = [.. g.Exterior.Select(p => new[] { p.Longitude, p.Latitude })],
            Holes = [.. g.Holes.Select(h => h.Select(p => new[] { p.Longitude, p.Latitude }).ToArray())],
        };
        return JsonSerializer.Serialize(doc, GeometryJson.Options);
    }

    private static (GeoCoordinate[] Exterior, GeoCoordinate[][] Holes) ReadGeometry(string json)
    {
        GeometryDocument? doc;
        try
        {
            doc = JsonSerializer.Deserialize<GeometryDocument>(json, GeometryJson.Options);
        }
        catch (JsonException ex)
        {
            throw new PersistenceException(PersistenceErrorKind.Corrupt, "Stored geofence geometry could not be read.", ex);
        }

        if (doc?.Exterior is null || doc.Exterior.Any(p => p is not { Length: 2 }) || (doc.Holes ?? []).Any(h => h is null || h.Any(p => p is not { Length: 2 })))
        {
            throw new PersistenceException(PersistenceErrorKind.Corrupt, "Stored geofence geometry is malformed.");
        }

        return ([.. doc.Exterior.Select(p => new GeoCoordinate(p[1], p[0]))], [.. (doc.Holes ?? []).Select(h => h.Select(p => new GeoCoordinate(p[1], p[0])).ToArray())]);
    }

    private sealed class GeometryDocument
    {
        public double[][]? Exterior { get; set; }

        public double[][][]? Holes { get; set; }
    }

    private static class GeometryJson
    {
        public static readonly JsonSerializerOptions Options = new()
        {
            PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
            UnmappedMemberHandling = System.Text.Json.Serialization.JsonUnmappedMemberHandling.Disallow,
            MaxDepth = 8,
        };
    }
}

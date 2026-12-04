using Microsoft.Data.Sqlite;
using TrigunAeroOS.Application.Abstractions.Persistence;
using TrigunAeroOS.Domain.Common;
using TrigunAeroOS.Domain.Missions;
using TrigunAeroOS.Infrastructure.Persistence.Sqlite;
using static TrigunAeroOS.Infrastructure.Persistence.Sqlite.SqliteValues;

namespace TrigunAeroOS.Infrastructure.Persistence.Repositories;

/// <summary>
/// Missions and their waypoints are saved together inside the caller's transaction. On update the
/// waypoint rows are replaced as a set, which keeps sequence numbers equal to list positions.
/// </summary>
internal sealed class SqliteMissionRepository(SqliteConnection connection, SqliteTransaction transaction) : IMissionRepository
{
    public Task AddAsync(Mission mission, CancellationToken cancellationToken) =>
        SqliteErrors.TranslateAsync(async () =>
        {
            ArgumentNullException.ThrowIfNull(mission);
            await using (var command = connection.Command(transaction, """
                INSERT INTO missions (id, owner_user_id, vehicle_id, name, status, schema_version, created_at_utc, updated_at_utc)
                VALUES ($id, $owner, $vehicle, $name, $status, $schema, $created, $updated);
                """))
            {
                Bind(command, mission)
                    .With("$owner", ToText(mission.OwnerUserId))
                    .With("$schema", mission.SchemaVersion)
                    .With("$created", ToText(mission.CreatedAtUtc));
                await command.ExecuteNonQueryAsync(cancellationToken).ConfigureAwait(false);
            }

            await InsertWaypointsAsync(mission, cancellationToken).ConfigureAwait(false);
        });

    public Task UpdateAsync(Mission mission, CancellationToken cancellationToken) =>
        SqliteErrors.TranslateAsync(async () =>
        {
            ArgumentNullException.ThrowIfNull(mission);
            await using (var command = connection.Command(transaction, """
                UPDATE missions SET vehicle_id = $vehicle, name = $name, status = $status, updated_at_utc = $updated
                WHERE id = $id;
                """))
            {
                Bind(command, mission);
                if (await command.ExecuteNonQueryAsync(cancellationToken).ConfigureAwait(false) == 0)
                {
                    throw new PersistenceException(PersistenceErrorKind.NotFound, "The mission to update does not exist.");
                }
            }

            await using (var delete = connection.Command(transaction, "DELETE FROM waypoints WHERE mission_id = $id;").With("$id", ToText(mission.Id)))
            {
                await delete.ExecuteNonQueryAsync(cancellationToken).ConfigureAwait(false);
            }

            await InsertWaypointsAsync(mission, cancellationToken).ConfigureAwait(false);
        });

    public Task<Mission?> GetByIdAsync(Guid id, CancellationToken cancellationToken) =>
        SqliteErrors.TranslateAsync(async () =>
        {
            var idText = ToText(id);
            await using var command = connection.Command(transaction, """
                SELECT id, owner_user_id, vehicle_id, name, status, schema_version, created_at_utc, updated_at_utc
                FROM missions WHERE id = $id;
                """).With("$id", idText);

            Guid missionId, ownerId;
            Guid? vehicleId;
            string name;
            MissionStatus status;
            int schemaVersion;
            DateTimeOffset created, updated;

            await using (var reader = await command.ExecuteReaderAsync(cancellationToken).ConfigureAwait(false))
            {
                if (!await reader.ReadAsync(cancellationToken).ConfigureAwait(false))
                {
                    return null;
                }

                missionId = ReadGuid(reader, 0);
                ownerId = ReadGuid(reader, 1);
                vehicleId = ReadNullableGuid(reader, 2);
                name = reader.GetString(3);
                status = ReadEnum<MissionStatus>(reader, 4);
                schemaVersion = reader.GetInt32(5);
                created = ReadTimestamp(reader, 6);
                updated = ReadTimestamp(reader, 7);
            }

            var waypoints = await ReadWaypointsAsync(idText, cancellationToken).ConfigureAwait(false);
            return Mission.Rehydrate(missionId, ownerId, vehicleId, name, status, schemaVersion, waypoints, created, updated);
        });

    public Task<IReadOnlyList<MissionSummary>> ListAsync(bool includeArchived, PageRequest page, CancellationToken cancellationToken) =>
        SqliteErrors.TranslateAsync<IReadOnlyList<MissionSummary>>(async () =>
        {
            await using var command = connection.Command(transaction, """
                SELECT m.id, m.name, m.status, m.owner_user_id, m.vehicle_id,
                       (SELECT count(*) FROM waypoints w WHERE w.mission_id = m.id),
                       m.updated_at_utc
                FROM missions m
                WHERE $include_archived = 1 OR m.status <> 'Archived'
                ORDER BY m.updated_at_utc DESC, m.id
                LIMIT $limit OFFSET $offset;
                """)
                .With("$include_archived", includeArchived ? 1 : 0)
                .With("$limit", page.Limit)
                .With("$offset", page.Offset);

            await using var reader = await command.ExecuteReaderAsync(cancellationToken).ConfigureAwait(false);
            var list = new List<MissionSummary>();
            while (await reader.ReadAsync(cancellationToken).ConfigureAwait(false))
            {
                list.Add(new MissionSummary(
                    ReadGuid(reader, 0),
                    reader.GetString(1),
                    ReadEnum<MissionStatus>(reader, 2),
                    ReadGuid(reader, 3),
                    ReadNullableGuid(reader, 4),
                    reader.GetInt32(5),
                    ReadTimestamp(reader, 6)));
            }

            return list;
        });

    private async Task InsertWaypointsAsync(Mission mission, CancellationToken cancellationToken)
    {
        if (mission.Waypoints.Count == 0)
        {
            return;
        }

        await using var command = connection.Command(transaction, """
            INSERT INTO waypoints (mission_id, sequence_number, latitude, longitude, altitude_m, altitude_reference, speed_mps)
            VALUES ($mission, $seq, $lat, $lon, $alt, $alt_ref, $speed);
            """);
        var mid = command.Parameters.Add("$mission", SqliteType.Text);
        var seq = command.Parameters.Add("$seq", SqliteType.Integer);
        var lat = command.Parameters.Add("$lat", SqliteType.Real);
        var lon = command.Parameters.Add("$lon", SqliteType.Real);
        var alt = command.Parameters.Add("$alt", SqliteType.Real);
        var altRef = command.Parameters.Add("$alt_ref", SqliteType.Text);
        var speed = command.Parameters.Add("$speed", SqliteType.Real);
        mid.Value = ToText(mission.Id);

        for (var i = 0; i < mission.Waypoints.Count; i++)
        {
            var w = mission.Waypoints[i];
            seq.Value = i;
            lat.Value = w.Coordinate.Latitude;
            lon.Value = w.Coordinate.Longitude;
            alt.Value = ToDb(w.AltitudeMeters);
            altRef.Value = ToText(w.AltitudeReference);
            speed.Value = ToDb(w.SpeedMetersPerSecond);
            await command.ExecuteNonQueryAsync(cancellationToken).ConfigureAwait(false);
        }
    }

    private async Task<List<Waypoint>> ReadWaypointsAsync(string missionId, CancellationToken cancellationToken)
    {
        await using var command = connection.Command(transaction, """
            SELECT sequence_number, latitude, longitude, altitude_m, altitude_reference, speed_mps
            FROM waypoints WHERE mission_id = $id ORDER BY sequence_number;
            """).With("$id", missionId);

        await using var reader = await command.ExecuteReaderAsync(cancellationToken).ConfigureAwait(false);
        var list = new List<Waypoint>();
        while (await reader.ReadAsync(cancellationToken).ConfigureAwait(false))
        {
            if (reader.GetInt32(0) != list.Count)
            {
                throw new PersistenceException(PersistenceErrorKind.Corrupt, "Mission waypoint sequence has a gap.");
            }

            list.Add(new Waypoint(
                new GeoCoordinate(reader.GetDouble(1), reader.GetDouble(2)),
                ReadNullableDouble(reader, 3),
                ReadEnum<AltitudeReference>(reader, 4),
                ReadNullableDouble(reader, 5)));
        }

        return list;
    }

    private static SqliteCommand Bind(SqliteCommand command, Mission m) =>
        command.With("$id", ToText(m.Id))
            .With("$vehicle", ToDb(m.VehicleId))
            .With("$name", m.Name)
            .With("$status", ToText(m.Status))
            .With("$updated", ToText(m.UpdatedAtUtc));
}

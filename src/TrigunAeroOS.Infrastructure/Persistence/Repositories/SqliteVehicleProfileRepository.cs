using Microsoft.Data.Sqlite;
using TrigunAeroOS.Application.Abstractions.Persistence;
using TrigunAeroOS.Domain.Missions;
using TrigunAeroOS.Domain.Vehicles;
using TrigunAeroOS.Infrastructure.Persistence.Sqlite;
using static TrigunAeroOS.Infrastructure.Persistence.Sqlite.SqliteValues;

namespace TrigunAeroOS.Infrastructure.Persistence.Repositories;

internal sealed class SqliteVehicleProfileRepository(SqliteConnection connection, SqliteTransaction transaction) : IVehicleProfileRepository
{
    private const string SelectColumns = "SELECT id, name, vehicle_type, protocol_profile, created_at_utc, updated_at_utc, max_altitude_m, max_altitude_reference, max_speed_mps, max_waypoints, altitude_references, limits_source FROM vehicles";

    public Task AddAsync(VehicleProfile vehicle, CancellationToken cancellationToken) =>
        SqliteErrors.TranslateAsync(async () =>
        {
            ArgumentNullException.ThrowIfNull(vehicle);
            await using var command = connection.Command(transaction, """
                INSERT INTO vehicles (id, name, vehicle_type, protocol_profile, created_at_utc, updated_at_utc,
                    max_altitude_m, max_altitude_reference, max_speed_mps, max_waypoints, altitude_references, limits_source)
                VALUES ($id, $name, $type, $protocol, $created, $updated, $max_alt, $max_alt_ref, $max_speed, $max_wp, $alt_refs, $source);
                """);
            Bind(command, vehicle).With("$created", ToText(vehicle.CreatedAtUtc));
            await command.ExecuteNonQueryAsync(cancellationToken).ConfigureAwait(false);
        });

    public Task UpdateAsync(VehicleProfile vehicle, CancellationToken cancellationToken) =>
        SqliteErrors.TranslateAsync(async () =>
        {
            ArgumentNullException.ThrowIfNull(vehicle);
            await using var command = connection.Command(transaction, """
                UPDATE vehicles SET name = $name, vehicle_type = $type, protocol_profile = $protocol, updated_at_utc = $updated,
                    max_altitude_m = $max_alt, max_altitude_reference = $max_alt_ref, max_speed_mps = $max_speed,
                    max_waypoints = $max_wp, altitude_references = $alt_refs, limits_source = $source
                WHERE id = $id;
                """);
            Bind(command, vehicle);
            if (await command.ExecuteNonQueryAsync(cancellationToken).ConfigureAwait(false) == 0)
            {
                throw new PersistenceException(PersistenceErrorKind.NotFound, "The vehicle profile to update does not exist.");
            }
        });

    public Task<VehicleProfile?> GetByIdAsync(Guid id, CancellationToken cancellationToken) =>
        SqliteErrors.TranslateAsync(async () =>
        {
            await using var command = connection.Command(transaction, SelectColumns + " WHERE id = $id;").With("$id", ToText(id));
            await using var reader = await command.ExecuteReaderAsync(cancellationToken).ConfigureAwait(false);
            return await reader.ReadAsync(cancellationToken).ConfigureAwait(false) ? Read(reader) : null;
        });

    public Task<IReadOnlyList<VehicleProfile>> ListAsync(PageRequest page, CancellationToken cancellationToken) =>
        SqliteErrors.TranslateAsync<IReadOnlyList<VehicleProfile>>(async () =>
        {
            await using var command = connection.Command(transaction, SelectColumns + " ORDER BY name COLLATE NOCASE, id LIMIT $limit OFFSET $offset;")
                .With("$limit", page.Limit).With("$offset", page.Offset);
            await using var reader = await command.ExecuteReaderAsync(cancellationToken).ConfigureAwait(false);
            var list = new List<VehicleProfile>();
            while (await reader.ReadAsync(cancellationToken).ConfigureAwait(false))
            {
                list.Add(Read(reader));
            }

            return list;
        });

    private static SqliteCommand Bind(SqliteCommand command, VehicleProfile v) =>
        command.With("$id", ToText(v.Id))
            .With("$name", v.Name)
            .With("$type", v.VehicleType)
            .With("$protocol", ToDb(v.ProtocolProfile))
            .With("$updated", ToText(v.UpdatedAtUtc))
            .With("$max_alt", ToDb(v.Limits.MaxAltitudeMeters))
            .With("$max_alt_ref", ToText(v.Limits.MaxAltitudeReference))
            .With("$max_speed", ToDb(v.Limits.MaxSpeedMetersPerSecond))
            .With("$max_wp", v.Limits.MaxWaypoints is { } n ? n : DBNull.Value)
            .With("$alt_refs", string.Join(',', v.Limits.SupportedAltitudeReferences))
            .With("$source", ToDb(v.Limits.Source));

    private static VehicleProfile Read(SqliteDataReader r)
    {
        try
        {
            var references = r.GetString(10).Split(',', StringSplitOptions.RemoveEmptyEntries)
                .Select(t => Enum.TryParse<AltitudeReference>(t, ignoreCase: false, out var v) ? v : throw new FormatException());
            var limits = new VehicleLimits(
                ReadNullableDouble(r, 6),
                ReadEnum<AltitudeReference>(r, 7),
                ReadNullableDouble(r, 8),
                r.IsDBNull(9) ? null : checked((int)r.GetInt64(9)),
                references.ToList(),
                ReadNullableString(r, 11));
            return VehicleProfile.Rehydrate(ReadGuid(r, 0), r.GetString(1), r.GetString(2), ReadNullableString(r, 3), ReadTimestamp(r, 4), ReadTimestamp(r, 5), limits);
        }
        catch (Exception ex) when (ex is FormatException or Domain.Common.DomainValidationException)
        {
            throw new PersistenceException(PersistenceErrorKind.Corrupt, "Stored vehicle limits could not be read.");
        }
    }
}

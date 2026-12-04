using Microsoft.Data.Sqlite;
using TrigunAeroOS.Application.Abstractions.Persistence;
using TrigunAeroOS.Domain.Vehicles;
using TrigunAeroOS.Infrastructure.Persistence.Sqlite;
using static TrigunAeroOS.Infrastructure.Persistence.Sqlite.SqliteValues;

namespace TrigunAeroOS.Infrastructure.Persistence.Repositories;

internal sealed class SqliteVehicleProfileRepository(SqliteConnection connection, SqliteTransaction transaction) : IVehicleProfileRepository
{
    private const string SelectColumns = "SELECT id, name, vehicle_type, protocol_profile, created_at_utc, updated_at_utc FROM vehicles";

    public Task AddAsync(VehicleProfile vehicle, CancellationToken cancellationToken) =>
        SqliteErrors.TranslateAsync(async () =>
        {
            ArgumentNullException.ThrowIfNull(vehicle);
            await using var command = connection.Command(transaction, """
                INSERT INTO vehicles (id, name, vehicle_type, protocol_profile, created_at_utc, updated_at_utc)
                VALUES ($id, $name, $type, $protocol, $created, $updated);
                """);
            Bind(command, vehicle).With("$created", ToText(vehicle.CreatedAtUtc));
            await command.ExecuteNonQueryAsync(cancellationToken).ConfigureAwait(false);
        });

    public Task UpdateAsync(VehicleProfile vehicle, CancellationToken cancellationToken) =>
        SqliteErrors.TranslateAsync(async () =>
        {
            ArgumentNullException.ThrowIfNull(vehicle);
            await using var command = connection.Command(transaction, """
                UPDATE vehicles SET name = $name, vehicle_type = $type, protocol_profile = $protocol, updated_at_utc = $updated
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
            .With("$updated", ToText(v.UpdatedAtUtc));

    private static VehicleProfile Read(SqliteDataReader r) =>
        VehicleProfile.Rehydrate(ReadGuid(r, 0), r.GetString(1), r.GetString(2), ReadNullableString(r, 3), ReadTimestamp(r, 4), ReadTimestamp(r, 5));
}

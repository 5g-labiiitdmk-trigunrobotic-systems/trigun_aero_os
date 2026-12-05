using Microsoft.Data.Sqlite;
using TrigunAeroOS.Application.Abstractions.Persistence;
using TrigunAeroOS.Domain.Users;
using TrigunAeroOS.Infrastructure.Persistence.Sqlite;
using static TrigunAeroOS.Infrastructure.Persistence.Sqlite.SqliteValues;

namespace TrigunAeroOS.Infrastructure.Persistence.Repositories;

internal sealed class SqliteUserRepository(SqliteConnection connection, SqliteTransaction transaction) : IUserRepository
{
    private const string SelectColumns = "SELECT id, username, display_name, role, is_active, created_at_utc, updated_at_utc FROM users";

    public Task AddAsync(User user, CancellationToken cancellationToken) =>
        SqliteErrors.TranslateAsync(async () =>
        {
            ArgumentNullException.ThrowIfNull(user);
            await using var command = connection.Command(transaction, """
                INSERT INTO users (id, username, display_name, role, is_active, created_at_utc, updated_at_utc)
                VALUES ($id, $username, $display_name, $role, $is_active, $created, $updated);
                """);
            Bind(command, user);
            command.With("$username", user.Username).With("$created", ToText(user.CreatedAtUtc));
            await command.ExecuteNonQueryAsync(cancellationToken).ConfigureAwait(false);
        });

    public Task UpdateAsync(User user, CancellationToken cancellationToken) =>
        SqliteErrors.TranslateAsync(async () =>
        {
            ArgumentNullException.ThrowIfNull(user);

            // Username and creation time are immutable, so they are not written here.
            await using var command = connection.Command(transaction, """
                UPDATE users SET display_name = $display_name, role = $role, is_active = $is_active, updated_at_utc = $updated
                WHERE id = $id;
                """);
            Bind(command, user);
            if (await command.ExecuteNonQueryAsync(cancellationToken).ConfigureAwait(false) == 0)
            {
                throw new PersistenceException(PersistenceErrorKind.NotFound, "The user to update does not exist.");
            }
        });

    public Task<User?> GetByIdAsync(Guid id, CancellationToken cancellationToken) =>
        SqliteErrors.TranslateAsync(async () =>
        {
            await using var command = connection.Command(transaction, SelectColumns + " WHERE id = $id;").With("$id", ToText(id));
            return await ReadSingleAsync(command, cancellationToken).ConfigureAwait(false);
        });

    public Task<User?> GetByUsernameAsync(string username, CancellationToken cancellationToken) =>
        SqliteErrors.TranslateAsync(async () =>
        {
            ArgumentNullException.ThrowIfNull(username);
            await using var command = connection.Command(transaction, SelectColumns + " WHERE username = $username COLLATE NOCASE;")
                .With("$username", username.Trim());
            return await ReadSingleAsync(command, cancellationToken).ConfigureAwait(false);
        });

    public Task<IReadOnlyList<User>> ListAsync(PageRequest page, CancellationToken cancellationToken) =>
        SqliteErrors.TranslateAsync<IReadOnlyList<User>>(async () =>
        {
            await using var command = connection.Command(transaction, SelectColumns + " ORDER BY username COLLATE NOCASE, id LIMIT $limit OFFSET $offset;")
                .With("$limit", page.Limit).With("$offset", page.Offset);
            await using var reader = await command.ExecuteReaderAsync(cancellationToken).ConfigureAwait(false);
            var users = new List<User>();
            while (await reader.ReadAsync(cancellationToken).ConfigureAwait(false))
            {
                users.Add(Read(reader));
            }

            return users;
        });

    public Task<int> CountAsync(CancellationToken cancellationToken) =>
        SqliteErrors.TranslateAsync(async () =>
        {
            await using var command = connection.Command(transaction, "SELECT count(*) FROM users;");
            return Convert.ToInt32(await command.ExecuteScalarAsync(cancellationToken).ConfigureAwait(false), System.Globalization.CultureInfo.InvariantCulture);
        });

    public Task<int> CountActiveInRoleAsync(UserRole role, CancellationToken cancellationToken) =>
        SqliteErrors.TranslateAsync(async () =>
        {
            await using var command = connection.Command(transaction, "SELECT count(*) FROM users WHERE role = $role AND is_active = 1;")
                .With("$role", ToText(role));
            return Convert.ToInt32(await command.ExecuteScalarAsync(cancellationToken).ConfigureAwait(false), System.Globalization.CultureInfo.InvariantCulture);
        });

    private static void Bind(SqliteCommand command, User user) =>
        command.With("$id", ToText(user.Id))
            .With("$display_name", user.DisplayName)
            .With("$role", ToText(user.Role))
            .With("$is_active", user.IsActive ? 1 : 0)
            .With("$updated", ToText(user.UpdatedAtUtc));

    private static async Task<User?> ReadSingleAsync(SqliteCommand command, CancellationToken cancellationToken)
    {
        await using var reader = await command.ExecuteReaderAsync(cancellationToken).ConfigureAwait(false);
        return await reader.ReadAsync(cancellationToken).ConfigureAwait(false) ? Read(reader) : null;
    }

    private static User Read(SqliteDataReader r) =>
        User.Rehydrate(
            ReadGuid(r, 0),
            r.GetString(1),
            r.GetString(2),
            ReadEnum<UserRole>(r, 3),
            r.GetInt64(4) == 1,
            ReadTimestamp(r, 5),
            ReadTimestamp(r, 6));
}

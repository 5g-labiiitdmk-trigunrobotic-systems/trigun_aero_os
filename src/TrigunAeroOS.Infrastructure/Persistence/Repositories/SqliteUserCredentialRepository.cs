using Microsoft.Data.Sqlite;
using TrigunAeroOS.Application.Abstractions.Persistence;
using TrigunAeroOS.Domain.Security;
using TrigunAeroOS.Infrastructure.Persistence.Sqlite;
using static TrigunAeroOS.Infrastructure.Persistence.Sqlite.SqliteValues;

namespace TrigunAeroOS.Infrastructure.Persistence.Repositories;

internal sealed class SqliteUserCredentialRepository(SqliteConnection connection, SqliteTransaction transaction) : IUserCredentialRepository
{
    public Task AddAsync(UserCredential credential, CancellationToken cancellationToken) =>
        SqliteErrors.TranslateAsync(async () =>
        {
            ArgumentNullException.ThrowIfNull(credential);
            await using var command = connection.Command(transaction, """
                INSERT INTO user_credentials (user_id, password_hash, password_changed_at_utc, must_change_password, failed_attempts, locked_until_utc)
                VALUES ($user_id, $hash, $changed, $must_change, $failed, $locked_until);
                """);
            Bind(command, credential);
            await command.ExecuteNonQueryAsync(cancellationToken).ConfigureAwait(false);
        });

    public Task UpdateAsync(UserCredential credential, CancellationToken cancellationToken) =>
        SqliteErrors.TranslateAsync(async () =>
        {
            ArgumentNullException.ThrowIfNull(credential);
            await using var command = connection.Command(transaction, """
                UPDATE user_credentials
                SET password_hash = $hash, password_changed_at_utc = $changed, must_change_password = $must_change,
                    failed_attempts = $failed, locked_until_utc = $locked_until
                WHERE user_id = $user_id;
                """);
            Bind(command, credential);
            if (await command.ExecuteNonQueryAsync(cancellationToken).ConfigureAwait(false) == 0)
            {
                throw new PersistenceException(PersistenceErrorKind.NotFound, "The credential to update does not exist.");
            }
        });

    public Task<UserCredential?> GetByUserIdAsync(Guid userId, CancellationToken cancellationToken) =>
        SqliteErrors.TranslateAsync(async () =>
        {
            await using var command = connection.Command(transaction, """
                SELECT user_id, password_hash, password_changed_at_utc, must_change_password, failed_attempts, locked_until_utc
                FROM user_credentials WHERE user_id = $user_id;
                """).With("$user_id", ToText(userId));
            await using var reader = await command.ExecuteReaderAsync(cancellationToken).ConfigureAwait(false);
            if (!await reader.ReadAsync(cancellationToken).ConfigureAwait(false))
            {
                return null;
            }

            return UserCredential.Rehydrate(
                ReadGuid(reader, 0),
                reader.GetString(1),
                ReadTimestamp(reader, 2),
                reader.GetInt64(3) == 1,
                checked((int)reader.GetInt64(4)),
                ReadNullableTimestamp(reader, 5));
        });

    private static void Bind(SqliteCommand command, UserCredential credential) =>
        command.With("$user_id", ToText(credential.UserId))
            .With("$hash", credential.PasswordHash)
            .With("$changed", ToText(credential.PasswordChangedAtUtc))
            .With("$must_change", credential.MustChangePassword ? 1 : 0)
            .With("$failed", credential.FailedAttempts)
            .With("$locked_until", ToDb(credential.LockedUntilUtc));
}

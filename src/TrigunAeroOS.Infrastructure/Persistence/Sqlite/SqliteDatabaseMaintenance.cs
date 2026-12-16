using System.Globalization;
using System.Text;
using Microsoft.Data.Sqlite;
using Microsoft.Extensions.Logging;
using TrigunAeroOS.Application.Abstractions.Persistence;
using TrigunAeroOS.Infrastructure.FileStorage;

namespace TrigunAeroOS.Infrastructure.Persistence.Sqlite;

/// <summary>
/// Creates, migrates, checks, backs up and restores the SQLite database (APP-005, APP-006).
/// Backups use SQLite's online backup API, so they are consistent even while the app is running.
/// </summary>
internal sealed partial class SqliteDatabaseMaintenance(
    SqliteConnectionFactory connectionFactory,
    AppDataPaths paths,
    TimeProvider timeProvider,
    ILogger<SqliteDatabaseMaintenance> logger) : IDatabaseMaintenance
{
    private const int MaxReasonLength = 32;

    public async Task<DatabaseInitializationResult> InitializeAsync(CancellationToken cancellationToken)
    {
        paths.EnsureCreated();
        var isNew = !File.Exists(connectionFactory.DatabaseFile);

        try
        {
            int before;
            await using (var connection = await connectionFactory.OpenAsync(cancellationToken).ConfigureAwait(false))
            {
                if (!isNew && !await IntegrityOkAsync(connection, cancellationToken).ConfigureAwait(false))
                {
                    throw new PersistenceException(PersistenceErrorKind.Corrupt, "The database failed its integrity check. It was left untouched; restore a backup.");
                }

                before = await SqliteMigrator.GetCurrentVersionAsync(connection, cancellationToken).ConfigureAwait(false);
            }

            string? backupPath = null;
            if (before > 0 && before < SqliteMigrator.LatestVersion)
            {
                backupPath = await BackupAsync($"pre-migration-v{before}", cancellationToken).ConfigureAwait(false);
            }

            int after;
            await using (var connection = await connectionFactory.OpenAsync(cancellationToken).ConfigureAwait(false))
            {
                await SetWalModeAsync(connection, cancellationToken).ConfigureAwait(false);
                after = await SqliteMigrator.MigrateAsync(connection, timeProvider, cancellationToken).ConfigureAwait(false);
            }

            LogInitialized(before, after, backupPath is not null);
            return new DatabaseInitializationResult(before, after, backupPath);
        }
        catch (SqliteException ex)
        {
            // Do not keep a damaged or refused file locked; the operator may need to replace it.
            connectionFactory.ReleasePooledConnections();
            throw SqliteErrors.Translate(ex);
        }
        catch (PersistenceException)
        {
            connectionFactory.ReleasePooledConnections();
            throw;
        }
    }

    public async Task<bool> CheckIntegrityAsync(CancellationToken cancellationToken)
    {
        try
        {
            await using var connection = await connectionFactory.OpenAsync(cancellationToken).ConfigureAwait(false);
            return await IntegrityOkAsync(connection, cancellationToken).ConfigureAwait(false);
        }
        catch (SqliteException ex)
        {
            throw SqliteErrors.Translate(ex);
        }
    }

    public async Task<string> BackupAsync(string reason, CancellationToken cancellationToken)
    {
        Directory.CreateDirectory(paths.Backups);
        var stamp = timeProvider.GetUtcNow().UtcDateTime.ToString("yyyyMMdd'T'HHmmssfff'Z'", CultureInfo.InvariantCulture);
        var target = Path.Combine(paths.Backups, $"trigun-aeroos-{stamp}-{SanitizeReason(reason)}.db");

        try
        {
            await using (var source = await connectionFactory.OpenAsync(cancellationToken).ConfigureAwait(false))
            await using (var destination = new SqliteConnection(new SqliteConnectionStringBuilder { DataSource = target, Mode = SqliteOpenMode.ReadWriteCreate, Pooling = false }.ToString()))
            {
                await destination.OpenAsync(cancellationToken).ConfigureAwait(false);
                source.BackupDatabase(destination);
            }

            await using (var check = await OpenReadOnlyAsync(target, cancellationToken).ConfigureAwait(false))
            {
                if (!await IntegrityOkAsync(check, cancellationToken).ConfigureAwait(false))
                {
                    throw new PersistenceException(PersistenceErrorKind.Corrupt, "The new backup failed its integrity check.");
                }
            }

            var fileName = Path.GetFileName(target);
            LogBackupCreated(fileName);
            return target;
        }
        catch (Exception ex) when (ex is SqliteException or IOException or PersistenceException)
        {
            // A backup that did not finish (for example on a full disk) must not be left looking
            // like a usable one (Phase 8, storage pressure).
            DeletePartialBackup(target);
            throw ex is SqliteException sqlite ? SqliteErrors.Translate(sqlite) : ex;
        }
    }

    private static void DeletePartialBackup(string target)
    {
        foreach (var file in new[] { target, target + "-journal", target + "-wal", target + "-shm" })
        {
            try
            {
                File.Delete(file);
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                // Best effort; the original error is what the caller needs to see.
            }
        }
    }

    public async Task RestoreAsync(string backupPath, CancellationToken cancellationToken)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(backupPath);
        var fullBackupPath = Path.GetFullPath(backupPath);
        if (!File.Exists(fullBackupPath))
        {
            throw new PersistenceException(PersistenceErrorKind.NotFound, "The backup file does not exist.");
        }

        try
        {
            // 1. Verify the backup before touching the live database.
            await using (var backup = await OpenReadOnlyAsync(fullBackupPath, cancellationToken).ConfigureAwait(false))
            {
                if (!await IntegrityOkAsync(backup, cancellationToken).ConfigureAwait(false))
                {
                    throw new PersistenceException(PersistenceErrorKind.Corrupt, "The backup failed its integrity check and was not restored.");
                }

                var version = await SqliteMigrator.GetCurrentVersionAsync(backup, cancellationToken).ConfigureAwait(false);
                if (version == 0)
                {
                    throw new PersistenceException(PersistenceErrorKind.Corrupt, "The file is not a Trigun AeroOS database backup.");
                }
            }

            // 2. Keep the current database so the restore itself can be undone.
            if (File.Exists(connectionFactory.DatabaseFile))
            {
                await BackupAsync("pre-restore", cancellationToken).ConfigureAwait(false);
            }

            // 3. Copy the backup over the live database with the online backup API, then migrate it forward.
            SqliteConnection.ClearAllPools();
            await using (var backup = await OpenReadOnlyAsync(fullBackupPath, cancellationToken).ConfigureAwait(false))
            await using (var live = await connectionFactory.OpenAsync(cancellationToken).ConfigureAwait(false))
            {
                backup.BackupDatabase(live);
            }

            var restoredName = Path.GetFileName(fullBackupPath);
            LogRestored(restoredName);
            await InitializeAsync(cancellationToken).ConfigureAwait(false);
        }
        catch (SqliteException ex)
        {
            throw SqliteErrors.Translate(ex);
        }
    }

    private static async Task<SqliteConnection> OpenReadOnlyAsync(string file, CancellationToken cancellationToken)
    {
        var connection = new SqliteConnection(new SqliteConnectionStringBuilder
        {
            DataSource = file,
            Mode = SqliteOpenMode.ReadOnly,
            Pooling = false,
        }.ToString());
        await connection.OpenAsync(cancellationToken).ConfigureAwait(false);
        return connection;
    }

    private static async Task<bool> IntegrityOkAsync(SqliteConnection connection, CancellationToken cancellationToken)
    {
        await using var command = connection.CreateCommand();
        command.CommandText = "PRAGMA integrity_check;";
        var result = await command.ExecuteScalarAsync(cancellationToken).ConfigureAwait(false) as string;
        if (!string.Equals(result, "ok", StringComparison.Ordinal))
        {
            return false;
        }

        command.CommandText = "PRAGMA foreign_key_check;";
        await using var reader = await command.ExecuteReaderAsync(cancellationToken).ConfigureAwait(false);
        return !await reader.ReadAsync(cancellationToken).ConfigureAwait(false);
    }

    private static async Task SetWalModeAsync(SqliteConnection connection, CancellationToken cancellationToken)
    {
        // WAL lets readers continue while a writer commits; it is a persistent database setting.
        await using var command = connection.CreateCommand();
        command.CommandText = "PRAGMA journal_mode = WAL;";
        await command.ExecuteScalarAsync(cancellationToken).ConfigureAwait(false);
    }

    private static string SanitizeReason(string reason)
    {
        var builder = new StringBuilder();
        foreach (var c in (reason ?? string.Empty).ToLowerInvariant())
        {
            if (builder.Length >= MaxReasonLength)
            {
                break;
            }

            builder.Append(c is (>= 'a' and <= 'z') or (>= '0' and <= '9') ? c : '-');
        }

        return builder.Length == 0 ? "manual" : builder.ToString();
    }

    [LoggerMessage(EventId = 2001, Level = LogLevel.Information, Message = "Database ready: schema version {Before} -> {After}; pre-migration backup taken: {BackupTaken}")]
    private partial void LogInitialized(int before, int after, bool backupTaken);

    [LoggerMessage(EventId = 2002, Level = LogLevel.Information, Message = "Database backup created: {BackupFile}")]
    private partial void LogBackupCreated(string backupFile);

    [LoggerMessage(EventId = 2003, Level = LogLevel.Warning, Message = "Database restored from backup {BackupFile}")]
    private partial void LogRestored(string backupFile);
}

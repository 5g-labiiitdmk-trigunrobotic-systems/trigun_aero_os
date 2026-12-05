namespace TrigunAeroOS.Application.Abstractions.Persistence;

/// <summary>Result of preparing the database at startup.</summary>
/// <param name="SchemaVersionBefore">Schema version found on disk (0 for a new database).</param>
/// <param name="SchemaVersionAfter">Schema version after migrations.</param>
/// <param name="PreMigrationBackupPath">Backup taken before migrating an existing database, if any.</param>
public sealed record DatabaseInitializationResult(int SchemaVersionBefore, int SchemaVersionAfter, string? PreMigrationBackupPath);

/// <summary>Database lifecycle operations: create/migrate, integrity check, backup and restore (APP-005).</summary>
public interface IDatabaseMaintenance
{
    /// <summary>
    /// Creates or migrates the database. An existing database is backed up before any migration runs,
    /// and the integrity check must pass first. A database newer than this build is refused.
    /// </summary>
    Task<DatabaseInitializationResult> InitializeAsync(CancellationToken cancellationToken);

    /// <summary>Runs SQLite's integrity check. Returns true when the database is healthy.</summary>
    Task<bool> CheckIntegrityAsync(CancellationToken cancellationToken);

    /// <summary>Writes a consistent online backup and returns its path.</summary>
    Task<string> BackupAsync(string reason, CancellationToken cancellationToken);

    /// <summary>
    /// Replaces the database with a backup after verifying the backup's integrity and schema version.
    /// The current database is backed up first, so a restore can itself be undone.
    /// </summary>
    Task RestoreAsync(string backupPath, CancellationToken cancellationToken);
}

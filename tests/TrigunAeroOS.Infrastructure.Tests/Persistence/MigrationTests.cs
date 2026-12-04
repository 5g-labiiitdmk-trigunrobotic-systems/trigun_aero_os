using TrigunAeroOS.Application.Abstractions.Persistence;
using TrigunAeroOS.Infrastructure.Persistence.Sqlite;

namespace TrigunAeroOS.Infrastructure.Tests.Persistence;

public sealed class MigrationTests
{
    [Fact]
    public void Embedded_migrations_are_numbered_from_one_without_gaps()
    {
        Assert.NotEmpty(SqliteMigrator.Migrations);
        Assert.Equal(Enumerable.Range(1, SqliteMigrator.Migrations.Count), SqliteMigrator.Migrations.Select(m => m.Version));
    }

    [Fact]
    public async Task New_database_is_created_at_latest_version_in_wal_mode()
    {
        await using var db = await TestDatabase.CreateAsync(initialize: false);

        var result = await db.Maintenance.InitializeAsync(CancellationToken.None);

        Assert.Equal(0, result.SchemaVersionBefore);
        Assert.Equal(SqliteMigrator.LatestVersion, result.SchemaVersionAfter);
        Assert.Null(result.PreMigrationBackupPath);
        Assert.Equal("wal", await db.ScalarAsync("PRAGMA journal_mode;"));
        Assert.Equal(1L, await db.ScalarAsync("PRAGMA foreign_keys;"));
    }

    [Fact]
    public async Task Initialize_is_idempotent_and_takes_no_backup_when_nothing_to_do()
    {
        await using var db = await TestDatabase.CreateAsync();

        var again = await db.Maintenance.InitializeAsync(CancellationToken.None);

        Assert.Equal(SqliteMigrator.LatestVersion, again.SchemaVersionBefore);
        Assert.Equal(SqliteMigrator.LatestVersion, again.SchemaVersionAfter);
        Assert.Null(again.PreMigrationBackupPath);
        Assert.Empty(Directory.GetFiles(db.Paths.Backups));
    }

    [Fact]
    public async Task Edited_migration_history_stops_startup()
    {
        await using var db = await TestDatabase.CreateAsync();
        await db.ExecuteRawAsync("UPDATE schema_migrations SET checksum = 'tampered' WHERE version = 1;");

        var ex = await Assert.ThrowsAsync<PersistenceException>(() => db.Maintenance.InitializeAsync(CancellationToken.None));
        Assert.Equal(PersistenceErrorKind.Corrupt, ex.Kind);
    }

    [Fact]
    public async Task Database_from_a_newer_build_is_refused()
    {
        await using var db = await TestDatabase.CreateAsync();
        await db.ExecuteRawAsync($"INSERT INTO schema_migrations VALUES ({SqliteMigrator.LatestVersion + 1}, 'future', 'x', '2030-01-01T00:00:00.0000000Z');");

        var ex = await Assert.ThrowsAsync<PersistenceException>(() => db.Maintenance.InitializeAsync(CancellationToken.None));
        Assert.Equal(PersistenceErrorKind.Corrupt, ex.Kind);
        Assert.Contains("newer", ex.Message, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public async Task Corrupt_file_is_reported_and_left_untouched()
    {
        await using var db = await TestDatabase.CreateAsync(initialize: false);
        db.Paths.EnsureCreated();
        var garbage = new byte[8192];
        Random.Shared.NextBytes(garbage);
        await File.WriteAllBytesAsync(db.Paths.DatabaseFile, garbage);

        var ex = await Assert.ThrowsAsync<PersistenceException>(() => db.Maintenance.InitializeAsync(CancellationToken.None));

        Assert.Equal(PersistenceErrorKind.Corrupt, ex.Kind);
        Assert.Equal(garbage, await File.ReadAllBytesAsync(db.Paths.DatabaseFile));
    }
}

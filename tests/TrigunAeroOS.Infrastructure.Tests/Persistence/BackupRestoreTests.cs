using TrigunAeroOS.Application.Abstractions.Persistence;
using TrigunAeroOS.Domain.Users;
using static TrigunAeroOS.Infrastructure.Tests.Persistence.TestDatabase;

namespace TrigunAeroOS.Infrastructure.Tests.Persistence;

public sealed class BackupRestoreTests
{
    private static readonly CancellationToken Ct = CancellationToken.None;

    [Fact]
    public async Task Backup_then_restore_returns_to_the_backed_up_state()
    {
        await using var db = await TestDatabase.CreateAsync();
        var kept = await Seed.UserAsync(db, "kept");

        var backup = await db.Maintenance.BackupAsync("before change", Ct);
        Assert.StartsWith(db.Paths.Backups, backup, StringComparison.Ordinal);
        Assert.EndsWith("-before-change.db", backup, StringComparison.Ordinal);

        var later = await Seed.UserAsync(db, "later");

        await db.Maintenance.RestoreAsync(backup, Ct);

        Assert.NotNull(await Seed.ReadAsync(db, u => u.Users.GetByIdAsync(kept.Id, Ct)));
        Assert.Null(await Seed.ReadAsync(db, u => u.Users.GetByIdAsync(later.Id, Ct)));

        // The state before the restore was kept, so the restore can be undone.
        Assert.Contains(Directory.GetFiles(db.Paths.Backups), f => f.EndsWith("-pre-restore.db", StringComparison.Ordinal));
        Assert.True(await db.Maintenance.CheckIntegrityAsync(Ct));
    }

    [Fact]
    public async Task Garbage_backup_is_refused_and_live_data_is_untouched()
    {
        await using var db = await TestDatabase.CreateAsync();
        var user = await Seed.UserAsync(db);
        var fake = Path.Combine(db.Root, "fake.db");
        await File.WriteAllTextAsync(fake, "this is not a database");

        await Assert.ThrowsAsync<PersistenceException>(() => db.Maintenance.RestoreAsync(fake, Ct));

        Assert.NotNull(await Seed.ReadAsync(db, u => u.Users.GetByIdAsync(user.Id, Ct)));
    }

    [Fact]
    public async Task Empty_sqlite_file_is_not_accepted_as_a_backup()
    {
        await using var db = await TestDatabase.CreateAsync();
        await using var other = await TestDatabase.CreateAsync(initialize: false);
        other.Paths.EnsureCreated();
        await other.ExecuteRawAsync("CREATE TABLE unrelated (x INTEGER);");

        var ex = await Assert.ThrowsAsync<PersistenceException>(() => db.Maintenance.RestoreAsync(other.Paths.DatabaseFile, Ct));
        Assert.Equal(PersistenceErrorKind.Corrupt, ex.Kind);
    }

    [Fact]
    public async Task Missing_backup_reports_not_found()
    {
        await using var db = await TestDatabase.CreateAsync();

        var ex = await Assert.ThrowsAsync<PersistenceException>(() => db.Maintenance.RestoreAsync(Path.Combine(db.Root, "nope.db"), Ct));
        Assert.Equal(PersistenceErrorKind.NotFound, ex.Kind);
    }

    [Fact]
    public async Task Backup_reason_is_sanitised_for_the_file_name()
    {
        await using var db = await TestDatabase.CreateAsync();

        var path = await db.Maintenance.BackupAsync("../../evil\\name", Ct);

        Assert.Equal(db.Paths.Backups, Path.GetDirectoryName(path));
        Assert.DoesNotContain("..", Path.GetFileName(path), StringComparison.Ordinal);
    }

    [Fact]
    public async Task Users_written_after_restore_persist()
    {
        await using var db = await TestDatabase.CreateAsync();
        var backup = await db.Maintenance.BackupAsync("base", Ct);
        await db.Maintenance.RestoreAsync(backup, Ct);

        var user = User.Create(Guid.NewGuid(), "after", "After", UserRole.Viewer, T0);
        await using (var uow = await db.UnitOfWork.BeginAsync(Ct))
        {
            await uow.Users.AddAsync(user, Ct);
            await uow.CommitAsync(Ct);
        }

        db.Reopen();
        Assert.NotNull(await Seed.ReadAsync(db, u => u.Users.GetByIdAsync(user.Id, Ct)));
    }
}

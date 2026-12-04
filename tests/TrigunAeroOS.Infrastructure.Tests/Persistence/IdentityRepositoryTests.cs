using Microsoft.Data.Sqlite;
using TrigunAeroOS.Domain.Security;
using TrigunAeroOS.Domain.Users;
using static TrigunAeroOS.Infrastructure.Tests.Persistence.TestDatabase;

namespace TrigunAeroOS.Infrastructure.Tests.Persistence;

public sealed class IdentityRepositoryTests
{
    private const string Hash = "$argon2id$v=19$m=64,t=1,p=1$c2FsdHNhbHQ$aGFzaGhhc2hoYXNoaGFzaA";
    private static readonly CancellationToken Ct = CancellationToken.None;

    [Fact]
    public async Task Credential_round_trip_and_update()
    {
        await using var db = await TestDatabase.CreateAsync();
        var user = await Seed.UserAsync(db);
        var credential = UserCredential.Create(user.Id, Hash, mustChangePassword: true, T0);
        await using (var uow = await db.UnitOfWork.BeginAsync(Ct))
        {
            await uow.Credentials.AddAsync(credential, Ct);
            await uow.CommitAsync(Ct);
        }

        credential.RecordFailure(new LockoutPolicy(1, TimeSpan.FromMinutes(1), TimeSpan.FromMinutes(1)), T0);
        await using (var uow = await db.UnitOfWork.BeginAsync(Ct))
        {
            await uow.Credentials.UpdateAsync(credential, Ct);
            await uow.CommitAsync(Ct);
        }

        var loaded = await Seed.ReadAsync(db, u => u.Credentials.GetByUserIdAsync(user.Id, Ct));
        Assert.NotNull(loaded);
        Assert.Equal(Hash, loaded.PasswordHash);
        Assert.True(loaded.MustChangePassword);
        Assert.Equal(1, loaded.FailedAttempts);
        Assert.Equal(T0.AddMinutes(1), loaded.LockedUntilUtc);
        Assert.Null(await Seed.ReadAsync(db, u => u.Credentials.GetByUserIdAsync(Guid.NewGuid(), Ct)));
    }

    [Fact]
    public async Task Session_round_trip_and_open_list()
    {
        await using var db = await TestDatabase.CreateAsync();
        var alice = await Seed.UserAsync(db, "alice");
        var bob = await Seed.UserAsync(db, "bob");
        var a1 = UserSession.Start(Guid.NewGuid(), alice.Id, TimeSpan.FromMinutes(15), TimeSpan.FromHours(12), T0);
        var a2 = UserSession.Start(Guid.NewGuid(), alice.Id, TimeSpan.FromMinutes(15), TimeSpan.FromHours(12), T0.AddMinutes(1));
        var b1 = UserSession.Start(Guid.NewGuid(), bob.Id, TimeSpan.FromMinutes(15), TimeSpan.FromHours(12), T0);
        await using (var uow = await db.UnitOfWork.BeginAsync(Ct))
        {
            await uow.Sessions.AddAsync(a1, Ct);
            await uow.Sessions.AddAsync(a2, Ct);
            await uow.Sessions.AddAsync(b1, Ct);
            a2.Lock();
            a1.End(SessionEndReason.SignedOut, T0.AddMinutes(5));
            await uow.Sessions.UpdateAsync(a1, Ct);
            await uow.Sessions.UpdateAsync(a2, Ct);
            await uow.CommitAsync(Ct);
        }

        var loaded = await Seed.ReadAsync(db, u => u.Sessions.GetByIdAsync(a1.Id, Ct));
        Assert.NotNull(loaded);
        Assert.Equal(SessionEndReason.SignedOut, loaded.EndReason);
        Assert.Equal(T0.AddMinutes(5), loaded.EndedAtUtc);
        Assert.Equal(T0.AddHours(12), loaded.AbsoluteExpiryUtc);
        Assert.Equal(TimeSpan.FromMinutes(15), loaded.IdleTimeout);

        var aliceOpen = await Seed.ReadAsync(db, u => u.Sessions.ListOpenAsync(alice.Id, Ct));
        Assert.Equal([a2.Id], aliceOpen.Select(s => s.Id));
        Assert.True(aliceOpen[0].IsLocked);
        Assert.Equal(2, (await Seed.ReadAsync(db, u => u.Sessions.ListOpenAsync(null, Ct))).Count);
    }

    [Fact]
    public async Task User_counts()
    {
        await using var db = await TestDatabase.CreateAsync();
        Assert.Equal(0, await Seed.ReadAsync(db, u => u.Users.CountAsync(Ct)));
        var admin = User.Create(Guid.NewGuid(), "admin", "Admin", UserRole.Administrator, T0);
        var retired = User.Create(Guid.NewGuid(), "retired", "Retired", UserRole.Administrator, T0);
        retired.Deactivate(T0);
        await using (var uow = await db.UnitOfWork.BeginAsync(Ct))
        {
            await uow.Users.AddAsync(admin, Ct);
            await uow.Users.AddAsync(retired, Ct);
            await uow.CommitAsync(Ct);
        }

        Assert.Equal(2, await Seed.ReadAsync(db, u => u.Users.CountAsync(Ct)));
        Assert.Equal(1, await Seed.ReadAsync(db, u => u.Users.CountActiveInRoleAsync(UserRole.Administrator, Ct)));
        Assert.Equal(0, await Seed.ReadAsync(db, u => u.Users.CountActiveInRoleAsync(UserRole.Viewer, Ct)));
    }

    [Theory]
    [InlineData("INSERT INTO user_credentials VALUES ('{0}', 'plain text password', '2026-12-04T10:00:00.0000000Z', 0, 0, NULL);")]
    [InlineData("INSERT INTO user_credentials VALUES ('{0}', '$x', '2026-12-04T10:00:00.0000000Z', 0, -1, NULL);")]
    [InlineData("INSERT INTO user_sessions VALUES ('00000000-0000-0000-0000-000000000001', '{0}', '2026-12-04T10:00:00.0000000Z', '2026-12-04T10:00:00.0000000Z', '2026-12-04T22:00:00.0000000Z', 900, 0, NULL, 'SignedOut');")]
    [InlineData("INSERT INTO user_sessions VALUES ('00000000-0000-0000-0000-000000000001', '{0}', '2026-12-04T10:00:00.0000000Z', '2026-12-04T10:00:00.0000000Z', '2026-12-04T09:00:00.0000000Z', 900, 0, NULL, 'None');")]
    public async Task Schema_refuses_rows_that_break_the_rules(string sqlTemplate)
    {
        await using var db = await TestDatabase.CreateAsync();
        var user = await Seed.UserAsync(db);
        var sql = string.Format(System.Globalization.CultureInfo.InvariantCulture, sqlTemplate, user.Id.ToString("D"));
        await Assert.ThrowsAsync<SqliteException>(() => db.ExecuteRawAsync(sql));
    }
}

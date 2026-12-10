using TrigunAeroOS.Domain.Common;
using TrigunAeroOS.Domain.Security;
using TrigunAeroOS.Domain.Users;
using static TrigunAeroOS.Domain.Tests.TestTime;

namespace TrigunAeroOS.Domain.Tests;

public sealed class RolePermissionTests
{
    // The whole matrix written out by hand, so any change to RolePermissions must change this table too.
    // Columns: Viewer, Analyst, Planner, Operator, Administrator.
    public static TheoryData<Permission, bool, bool, bool, bool, bool> Matrix => new()
    {
        { Permission.ViewVehicles,         true,  true,  true,  true,  true },
        { Permission.ManageVehicles,       false, false, false, false, true },
        { Permission.ViewMissions,         true,  true,  true,  true,  true },
        { Permission.EditMissions,         false, false, true,  false, true },
        { Permission.ArchiveMissions,      false, false, true,  false, true },
        { Permission.ViewFlightSessions,   true,  true,  true,  true,  true },
        { Permission.RecordFlightSessions, false, false, false, true,  true },
        { Permission.ViewAuditLog,         false, false, false, false, true },
        { Permission.ManageUsers,          false, false, false, false, true },
        { Permission.BackupDatabase,       false, false, false, false, true },
        { Permission.RestoreDatabase,      false, false, false, false, true },
        { Permission.ConnectTelemetrySources, false, false, false, true, true },
        { Permission.ViewMapLayers,        true,  true,  true,  true,  true },
        { Permission.ManageMapLayers,      false, false, true,  false, true },
        { Permission.ExportFlightData,     false, true,  false, true,  true },
        { Permission.ConnectVideoSources,  false, false, false, true,  true },
        { Permission.ViewDiagnostics,      false, false, false, true,  true },
    };

    [Theory]
    [MemberData(nameof(Matrix))]
    public void Matrix_grants_exactly_the_reviewed_permissions(Permission permission, bool viewer, bool analyst, bool planner, bool op, bool admin)
    {
        Assert.Equal(viewer, RolePermissions.Grants(UserRole.Viewer, permission));
        Assert.Equal(analyst, RolePermissions.Grants(UserRole.Analyst, permission));
        Assert.Equal(planner, RolePermissions.Grants(UserRole.Planner, permission));
        Assert.Equal(op, RolePermissions.Grants(UserRole.Operator, permission));
        Assert.Equal(admin, RolePermissions.Grants(UserRole.Administrator, permission));
    }

    [Fact]
    public void Table_covers_every_permission()
    {
        var listed = Matrix.Select(row => (Permission)row[0]).ToHashSet();
        Assert.Equal(Enum.GetValues<Permission>().ToHashSet(), listed);
    }

    [Fact]
    public void Unknown_role_gets_nothing()
    {
        Assert.Empty(RolePermissions.For((UserRole)99));
        Assert.False(RolePermissions.Grants((UserRole)99, Permission.ViewMissions));
    }

    [Fact]
    public void No_permission_controls_a_vehicle()
    {
        // Guardrail: this phase must not introduce flight-control or vehicle-command permissions.
        Assert.DoesNotContain(Enum.GetNames<Permission>(), n => n.Contains("Command", StringComparison.Ordinal) || n.Contains("Arm", StringComparison.Ordinal) || n.Contains("Control", StringComparison.Ordinal));
    }
}

public sealed class PasswordPolicyTests
{
    [Theory]
    [InlineData("", "alice")]
    [InlineData("short-pass1", "alice")]
    [InlineData("            ", "alice")]
    [InlineData("alice.longname", "Alice.LongName")]
    public void Rejects(string password, string username) => Assert.NotNull(PasswordPolicy.Check(password, username));

    [Fact]
    public void Rejects_overlong() => Assert.NotNull(PasswordPolicy.Check(new string('a', PasswordPolicy.MaxLength + 1), "alice"));

    [Theory]
    [InlineData("correct horse battery")]
    [InlineData("twelve chars")]
    [InlineData("अपना पासवर्ड यहाँ लिखें")]
    public void Accepts_long_passphrases_without_composition_rules(string password) => Assert.Null(PasswordPolicy.Check(password, "alice"));

    [Fact]
    public void Message_never_contains_the_password()
    {
        const string password = "secret";
        Assert.DoesNotContain(password, PasswordPolicy.Check(password, "alice")!, StringComparison.Ordinal);
    }
}

public sealed class LockoutPolicyTests
{
    [Theory]
    [InlineData(0, 0)]
    [InlineData(4, 0)]
    [InlineData(5, 1)]
    [InlineData(6, 2)]
    [InlineData(7, 4)]
    [InlineData(8, 8)]
    [InlineData(9, 15)]
    [InlineData(1000, 15)]
    public void Default_lockout_grows_and_is_capped(int failures, int minutes) =>
        Assert.Equal(TimeSpan.FromMinutes(minutes), LockoutPolicy.Default.LockoutFor(failures));
}

public sealed class UserCredentialTests
{
    private const string Hash = "$argon2id$v=19$m=8,t=1,p=1$c2FsdHNhbHQ$aGFzaGhhc2hoYXNoaGFzaA";

    [Fact]
    public void Failures_lock_then_success_clears()
    {
        var credential = UserCredential.Create(Guid.NewGuid(), Hash, mustChangePassword: false, T0);
        for (var i = 0; i < 4; i++)
        {
            Assert.Null(credential.RecordFailure(LockoutPolicy.Default, T0));
        }

        Assert.Equal(T0.AddMinutes(1), credential.RecordFailure(LockoutPolicy.Default, T0));
        Assert.True(credential.IsLockedOut(T0.AddSeconds(59)));
        Assert.False(credential.IsLockedOut(T0.AddMinutes(1)));

        credential.RecordSuccess();
        Assert.Equal(0, credential.FailedAttempts);
        Assert.Null(credential.LockedUntilUtc);
    }

    [Fact]
    public void Administrator_set_password_must_be_changed()
    {
        var credential = UserCredential.Create(Guid.NewGuid(), Hash, mustChangePassword: false, T0);
        credential.RecordFailure(LockoutPolicy.Default, T0);
        credential.SetPassword(Hash, setByAdministrator: true, T0.AddHours(1));
        Assert.True(credential.MustChangePassword);
        Assert.Equal(0, credential.FailedAttempts);
        Assert.Equal(T0.AddHours(1), credential.PasswordChangedAtUtc);

        credential.SetPassword(Hash, setByAdministrator: false, T0.AddHours(2));
        Assert.False(credential.MustChangePassword);
    }

    [Theory]
    [InlineData("")]
    [InlineData("plain-text-password")]
    public void Refuses_anything_that_is_not_an_encoded_hash(string hash) =>
        Assert.Throws<DomainValidationException>(() => UserCredential.Create(Guid.NewGuid(), hash, false, T0));
}

public sealed class UserSessionTests
{
    private static UserSession Start() => UserSession.Start(Guid.NewGuid(), Guid.NewGuid(), TimeSpan.FromMinutes(15), TimeSpan.FromHours(12), T0);

    [Fact]
    public void Idle_timeout_is_refreshed_by_activity()
    {
        var session = Start();
        Assert.True(session.IsUsable(T0.AddMinutes(14)));
        session.RecordActivity(T0.AddMinutes(14));
        Assert.True(session.IsUsable(T0.AddMinutes(28)));
        Assert.Equal(SessionEndReason.IdleTimeout, session.ExpiryReason(T0.AddMinutes(29)));
    }

    [Fact]
    public void Absolute_timeout_cannot_be_extended()
    {
        var session = Start();
        for (var t = T0; t < T0.AddHours(12); t = t.AddMinutes(10))
        {
            session.RecordActivity(t);
        }

        Assert.Equal(SessionEndReason.AbsoluteTimeout, session.ExpiryReason(T0.AddHours(12)));
        Assert.Throws<DomainValidationException>(() => session.Unlock(T0.AddHours(12)));
    }

    [Fact]
    public void Locked_session_is_not_usable_until_unlocked()
    {
        var session = Start();
        session.Lock();
        Assert.False(session.IsUsable(T0.AddMinutes(1)));
        session.Unlock(T0.AddMinutes(20));
        Assert.True(session.IsUsable(T0.AddMinutes(20)));
    }

    [Fact]
    public void Ending_is_final_and_keeps_the_first_reason()
    {
        var session = Start();
        session.End(SessionEndReason.SignedOut, T0.AddMinutes(1));
        session.End(SessionEndReason.Revoked, T0.AddMinutes(2));
        Assert.Equal(SessionEndReason.SignedOut, session.EndReason);
        Assert.Equal(T0.AddMinutes(1), session.EndedAtUtc);
        Assert.False(session.IsUsable(T0.AddMinutes(1)));
        Assert.Throws<DomainValidationException>(() => session.End(SessionEndReason.None, T0));
    }

    [Fact]
    public void Idle_timeout_longer_than_lifetime_is_refused() =>
        Assert.Throws<DomainValidationException>(() => UserSession.Start(Guid.NewGuid(), Guid.NewGuid(), TimeSpan.FromHours(2), TimeSpan.FromHours(1), T0));
}

using TrigunAeroOS.Application.Abstractions.Persistence;
using TrigunAeroOS.Application.Security;
using TrigunAeroOS.Domain.Common;
using TrigunAeroOS.Domain.Security;
using TrigunAeroOS.Domain.Users;
using static TrigunAeroOS.Infrastructure.Tests.Security.SecurityHarness;

namespace TrigunAeroOS.Infrastructure.Tests.Security;

/// <summary>End-to-end sign-in and permission behaviour over a real database (Phase 3 acceptance).</summary>
public sealed class SecurityFlowTests
{
    private static readonly CancellationToken Ct = CancellationToken.None;

    [Fact]
    public async Task First_run_creates_one_administrator_and_then_closes()
    {
        await using var h = await SecurityHarness.CreateAsync(withAdmin: false);
        Assert.True(await h.Desk.Setup.IsSetupRequiredAsync(Ct));

        Assert.False((await h.Desk.Setup.CreateFirstAdministratorAsync("admin", "Admin", "short", Ct)).Succeeded);
        Assert.True((await h.Desk.Setup.CreateFirstAdministratorAsync("admin", "Admin", AdminPassword, Ct)).Succeeded);

        Assert.False(await h.Desk.Setup.IsSetupRequiredAsync(Ct));
        var again = await Assert.ThrowsAsync<AuthorizationDeniedException>(() => h.Desk.Setup.CreateFirstAdministratorAsync("second", "Second", AdminPassword, Ct));
        Assert.Equal(DenialReason.RuleViolation, again.Reason);
    }

    [Fact]
    public async Task Two_simultaneous_first_run_setups_create_only_one_administrator()
    {
        await using var h = await SecurityHarness.CreateAsync(withAdmin: false);
        var a = h.NewDesk();
        var b = h.NewDesk();

        var results = await Task.WhenAll(
            Attempt(() => a.Setup.CreateFirstAdministratorAsync("first", "First", AdminPassword, Ct)),
            Attempt(() => b.Setup.CreateFirstAdministratorAsync("other", "Other", AdminPassword, Ct)));

        Assert.Equal(1, results.Count(ok => ok));
        Assert.Equal(1L, await h.Db.ScalarAsync("SELECT count(*) FROM users;"));

        static async Task<bool> Attempt(Func<Task<OperationResult>> setup)
        {
            try
            {
                return (await setup()).Succeeded;
            }
            catch (AuthorizationDeniedException)
            {
                return false;
            }
        }
    }

    [Fact]
    public async Task Sign_in_starts_a_session_and_sign_out_ends_it()
    {
        await using var h = await SecurityHarness.CreateAsync();
        var result = await h.Desk.Authentication.SignInAsync("ADMIN", AdminPassword, Ct);

        Assert.True(result.Succeeded);
        Assert.False(result.MustChangePassword);
        Assert.Equal(UserRole.Administrator, h.Desk.Session.Current!.Role);
        Assert.Equal(SessionState.Active, await h.Desk.Authentication.CheckSessionAsync(Ct));

        await h.Desk.Authentication.SignOutAsync(Ct);
        Assert.Null(h.Desk.Session.Current);
        Assert.Equal("SignedOut", await h.Db.ScalarAsync("SELECT end_reason FROM user_sessions;"));
        await Assert.ThrowsAsync<AuthorizationDeniedException>(() => h.Desk.Authorization.RequireAsync(Permission.ViewMissions, Ct));
    }

    [Fact]
    public async Task Unknown_user_and_wrong_password_look_the_same()
    {
        await using var h = await SecurityHarness.CreateAsync();
        var unknown = await h.Desk.Authentication.SignInAsync("nobody", AdminPassword, Ct);
        var wrong = await h.Desk.Authentication.SignInAsync(AdminName, "wrong password here", Ct);

        Assert.Equal(SignInOutcome.InvalidCredentials, unknown.Outcome);
        Assert.Equal(unknown, wrong);
        Assert.Null(h.Desk.Session.Current);
    }

    [Fact]
    public async Task Repeated_failures_lock_the_account_for_a_while()
    {
        await using var h = await SecurityHarness.CreateAsync();
        for (var i = 0; i < 4; i++)
        {
            Assert.Equal(SignInOutcome.InvalidCredentials, (await h.Desk.Authentication.SignInAsync(AdminName, "wrong password here", Ct)).Outcome);
        }

        var locked = await h.Desk.Authentication.SignInAsync(AdminName, "wrong password here", Ct);
        Assert.Equal(SignInOutcome.LockedOut, locked.Outcome);
        Assert.Equal(h.Clock.Now.AddMinutes(1), locked.LockedUntilUtc);

        // Even the right password is refused while locked.
        Assert.Equal(SignInOutcome.LockedOut, (await h.Desk.Authentication.SignInAsync(AdminName, AdminPassword, Ct)).Outcome);

        h.Clock.Advance(TimeSpan.FromMinutes(1));
        Assert.True((await h.Desk.Authentication.SignInAsync(AdminName, AdminPassword, Ct)).Succeeded);
        Assert.Equal(0L, await h.Db.ScalarAsync("SELECT failed_attempts FROM user_credentials;"));
    }

    [Fact]
    public async Task New_user_must_change_the_temporary_password_before_doing_anything()
    {
        await using var h = await SecurityHarness.CreateAsync();
        await h.SignInAdminAsync();
        await h.Desk.Users.CreateUserAsync("planner", "Planner", UserRole.Planner, "temporary password 1", Ct);

        var desk = h.NewDesk();
        var signIn = await desk.Authentication.SignInAsync("planner", "temporary password 1", Ct);
        Assert.True(signIn.MustChangePassword);
        var denied = await Assert.ThrowsAsync<AuthorizationDeniedException>(() => desk.Authorization.RequireAsync(Permission.ViewMissions, Ct));
        Assert.Equal(DenialReason.PasswordChangeRequired, denied.Reason);

        Assert.False((await desk.Authentication.ChangeOwnPasswordAsync("wrong current one", "planner passphrase 1", Ct)).Succeeded);
        Assert.False((await desk.Authentication.ChangeOwnPasswordAsync("temporary password 1", "short", Ct)).Succeeded);
        Assert.True((await desk.Authentication.ChangeOwnPasswordAsync("temporary password 1", "planner passphrase 1", Ct)).Succeeded);

        var user = await desk.Authorization.RequireAsync(Permission.EditMissions, Ct);
        Assert.Equal(UserRole.Planner, user.Role);
    }

    [Theory]
    [InlineData(UserRole.Viewer, Permission.EditMissions)]
    [InlineData(UserRole.Analyst, Permission.RecordFlightSessions)]
    [InlineData(UserRole.Planner, Permission.ManageUsers)]
    [InlineData(UserRole.Operator, Permission.RestoreDatabase)]
    public async Task Missing_permission_is_refused_and_audited(UserRole role, Permission permission)
    {
        await using var h = await SecurityHarness.CreateAsync();
        await h.SignInAdminAsync();
        var (_, desk) = await h.CreateReadyUserAsync("someone", role, "someone passphrase 1");

        var denied = await Assert.ThrowsAsync<AuthorizationDeniedException>(() => desk.Authorization.RequireAsync(permission, Ct));
        Assert.Equal(DenialReason.MissingPermission, denied.Reason);
        Assert.Equal(1L, await h.Db.ScalarAsync($"SELECT count(*) FROM audit_events WHERE event_type = 'auth.authorization_denied' AND details_json LIKE '%{permission}%';"));
    }

    [Fact]
    public async Task Role_change_takes_effect_on_the_next_check_without_signing_in_again()
    {
        await using var h = await SecurityHarness.CreateAsync();
        await h.SignInAdminAsync();
        var (id, desk) = await h.CreateReadyUserAsync("someone", UserRole.Planner, "someone passphrase 1");
        await desk.Authorization.RequireAsync(Permission.EditMissions, Ct);

        await h.Desk.Users.ChangeRoleAsync(id, UserRole.Viewer, Ct);
        await Assert.ThrowsAsync<AuthorizationDeniedException>(() => desk.Authorization.RequireAsync(Permission.EditMissions, Ct));
    }

    [Fact]
    public async Task Idle_session_locks_and_unlocks_with_the_same_password()
    {
        await using var h = await SecurityHarness.CreateAsync();
        await h.SignInAdminAsync();

        h.Clock.Advance(TimeSpan.FromMinutes(14));
        await h.Desk.Authentication.RecordActivityAsync(Ct);
        h.Clock.Advance(TimeSpan.FromMinutes(14));
        Assert.Equal(SessionState.Active, await h.Desk.Authentication.CheckSessionAsync(Ct));

        h.Clock.Advance(TimeSpan.FromMinutes(15));
        var denied = await Assert.ThrowsAsync<AuthorizationDeniedException>(() => h.Desk.Authorization.RequireAsync(Permission.ViewMissions, Ct));
        Assert.Equal(DenialReason.SessionLocked, denied.Reason);
        Assert.Equal(SessionState.Locked, await h.Desk.Authentication.CheckSessionAsync(Ct));

        Assert.Equal(SignInOutcome.InvalidCredentials, (await h.Desk.Authentication.UnlockAsync("wrong password here", Ct)).Outcome);
        Assert.True((await h.Desk.Authentication.UnlockAsync(AdminPassword, Ct)).Succeeded);
        await h.Desk.Authorization.RequireAsync(Permission.ViewMissions, Ct);
    }

    [Fact]
    public async Task Absolute_timeout_ends_the_session_even_with_activity()
    {
        await using var h = await SecurityHarness.CreateAsync();
        await h.SignInAdminAsync();
        for (var i = 0; i < 12 * 6; i++)
        {
            h.Clock.Advance(TimeSpan.FromMinutes(10));
            if (i < (12 * 6) - 1)
            {
                await h.Desk.Authorization.RequireAsync(Permission.ViewMissions, Ct);
            }
        }

        Assert.Equal(SessionState.SignedOut, await h.Desk.Authentication.CheckSessionAsync(Ct));
        Assert.Null(h.Desk.Session.Current);
        Assert.Equal("AbsoluteTimeout", await h.Db.ScalarAsync("SELECT end_reason FROM user_sessions;"));
    }

    [Fact]
    public async Task Deactivating_a_user_ends_their_session_at_once()
    {
        await using var h = await SecurityHarness.CreateAsync();
        await h.SignInAdminAsync();
        var (id, desk) = await h.CreateReadyUserAsync("operator", UserRole.Operator, "operator passphrase 1");

        await h.Desk.Users.DeactivateAsync(id, Ct);
        var denied = await Assert.ThrowsAsync<AuthorizationDeniedException>(() => desk.Authorization.RequireAsync(Permission.ViewMissions, Ct));
        Assert.Equal(DenialReason.SessionExpired, denied.Reason);
        Assert.Equal(SignInOutcome.AccountDisabled, (await desk.Authentication.SignInAsync("operator", "operator passphrase 1", Ct)).Outcome);

        await h.Desk.Users.ReactivateAsync(id, Ct);
        Assert.True((await desk.Authentication.SignInAsync("operator", "operator passphrase 1", Ct)).Succeeded);
    }

    [Fact]
    public async Task Administrator_cannot_lock_themselves_out()
    {
        await using var h = await SecurityHarness.CreateAsync();
        await h.SignInAdminAsync();
        var self = h.Desk.Session.Current!.UserId;

        Assert.Equal(DenialReason.RuleViolation, (await Assert.ThrowsAsync<AuthorizationDeniedException>(() => h.Desk.Users.DeactivateAsync(self, Ct))).Reason);
        Assert.Equal(DenialReason.RuleViolation, (await Assert.ThrowsAsync<AuthorizationDeniedException>(() => h.Desk.Users.ChangeRoleAsync(self, UserRole.Viewer, Ct))).Reason);
        Assert.Equal(1L, await h.Db.ScalarAsync("SELECT count(*) FROM users WHERE role = 'Administrator' AND is_active = 1;"));
    }

    [Fact]
    public async Task Duplicate_username_is_refused_case_insensitively()
    {
        await using var h = await SecurityHarness.CreateAsync();
        await h.SignInAdminAsync();
        var ex = await Assert.ThrowsAsync<PersistenceException>(() => h.Desk.Users.CreateUserAsync("ADMIN", "Copy", UserRole.Viewer, "temporary password 1", Ct));
        Assert.Equal(PersistenceErrorKind.Duplicate, ex.Kind);
    }

    [Fact]
    public async Task Weak_temporary_password_is_refused()
    {
        await using var h = await SecurityHarness.CreateAsync();
        await h.SignInAdminAsync();
        await Assert.ThrowsAsync<DomainValidationException>(() => h.Desk.Users.CreateUserAsync("viewer", "Viewer", UserRole.Viewer, "short", Ct));
    }

    [Fact]
    public async Task Sessions_left_open_by_a_crash_are_closed_at_startup()
    {
        await using var h = await SecurityHarness.CreateAsync();
        await h.SignInAdminAsync();

        // A new desk is a fresh process; the first one "crashed" without signing out.
        var restarted = h.NewDesk();
        Assert.Equal(1, await restarted.Authentication.CloseOrphanedSessionsAsync(Ct));
        Assert.Equal("ApplicationClosed", await h.Db.ScalarAsync("SELECT end_reason FROM user_sessions;"));
        await Assert.ThrowsAsync<AuthorizationDeniedException>(() => h.Desk.Authorization.RequireAsync(Permission.ViewMissions, Ct));
    }

    [Fact]
    public async Task Recovery_tool_needs_Windows_administrator_rights()
    {
        await using var h = await SecurityHarness.CreateAsync();
        for (var i = 0; i < 9; i++)
        {
            await h.Desk.Authentication.SignInAsync(AdminName, "wrong password here", Ct);
        }

        h.Os.Elevated = false;
        await Assert.ThrowsAsync<AuthorizationDeniedException>(() => h.Desk.Recovery.ResetAdministratorPasswordAsync(AdminName, "recovery password 1", Ct));

        h.Os.Elevated = true;
        Assert.False((await h.Desk.Recovery.ResetAdministratorPasswordAsync("nobody", "recovery password 1", Ct)).Succeeded);
        Assert.True((await h.Desk.Recovery.ResetAdministratorPasswordAsync(AdminName, "recovery password 1", Ct)).Succeeded);

        var signIn = await h.Desk.Authentication.SignInAsync(AdminName, "recovery password 1", Ct);
        Assert.True(signIn.Succeeded);
        Assert.True(signIn.MustChangePassword);
        Assert.Equal(1L, await h.Db.ScalarAsync("SELECT count(*) FROM audit_events WHERE event_type = 'security.administrator_recovery_reset';"));
    }

    [Fact]
    public async Task Passwords_never_reach_the_database_or_audit_log_in_plain_text()
    {
        await using var h = await SecurityHarness.CreateAsync();
        await h.SignInAdminAsync();
        await h.CreateReadyUserAsync("viewer", UserRole.Viewer, "viewer passphrase 1");
        await h.Desk.Authentication.SignInAsync("viewer", "a wrong passphrase", Ct);
        await h.Desk.Authentication.SignInAsync("nobody", "unknown user passphrase", Ct);

        var everything = (string?)await h.Db.ScalarAsync("""
            SELECT group_concat(v, '|') FROM (
                SELECT coalesce(details_json, '') AS v FROM audit_events
                UNION ALL SELECT password_hash FROM user_credentials)
            """);

        foreach (var secret in new[] { AdminPassword, "temporary password 1", "viewer passphrase 1", "a wrong passphrase", "unknown user passphrase" })
        {
            Assert.DoesNotContain(secret, everything!, StringComparison.OrdinalIgnoreCase);
        }
    }

    [Fact]
    public async Task Audit_log_needs_permission_and_records_the_sign_in_history()
    {
        await using var h = await SecurityHarness.CreateAsync();
        await h.Desk.Authentication.SignInAsync(AdminName, "wrong password here", Ct);
        await h.SignInAdminAsync();

        var events = await h.Desk.Audit.ListAsync(DateTimeOffset.MinValue, DateTimeOffset.MaxValue, PageRequest.First(), Ct);
        var types = events.Select(e => e.EventType).ToList();
        Assert.Contains(SecurityEventTypes.FirstAdministratorCreated, types);
        Assert.Contains(SecurityEventTypes.SignInFailed, types);
        Assert.Contains(SecurityEventTypes.SignedIn, types);

        await h.Desk.Authentication.SignOutAsync(Ct);
        await Assert.ThrowsAsync<AuthorizationDeniedException>(() => h.Desk.Audit.ListAsync(DateTimeOffset.MinValue, DateTimeOffset.MaxValue, PageRequest.First(), Ct));
    }
}

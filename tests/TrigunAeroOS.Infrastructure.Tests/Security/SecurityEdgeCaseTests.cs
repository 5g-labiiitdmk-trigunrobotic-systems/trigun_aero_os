using TrigunAeroOS.Application.Security;
using TrigunAeroOS.Domain.Common;
using TrigunAeroOS.Domain.Security;
using TrigunAeroOS.Domain.Users;
using static TrigunAeroOS.Infrastructure.Tests.Security.SecurityHarness;

namespace TrigunAeroOS.Infrastructure.Tests.Security;

/// <summary>
/// Phase 7: sign-in and user-administration paths that coverage showed were not exercised by
/// the Phase 3 flow tests (password reset, manual lock, unlock edge cases, exit, demotion).
/// </summary>
public sealed class SecurityEdgeCaseTests
{
    private static readonly CancellationToken Ct = CancellationToken.None;

    [Fact]
    public async Task Password_reset_ends_sessions_clears_lockout_and_forces_a_change()
    {
        await using var h = await SecurityHarness.CreateAsync();
        await h.SignInAdminAsync();
        var (id, desk) = await h.CreateReadyUserAsync("operator", UserRole.Operator, "operator passphrase 1");

        // Lock the operator out on a third desk, while their own session is open.
        var other = h.NewDesk();
        for (var i = 0; i < 5; i++)
        {
            await other.Authentication.SignInAsync("operator", "wrong password here", Ct);
        }

        await h.Desk.Users.ResetPasswordAsync(id, "fresh temporary 1", Ct);

        // The open session is gone, the lockout is cleared and the new password must be changed.
        await Assert.ThrowsAsync<AuthorizationDeniedException>(() => desk.Authorization.RequireAsync(Permission.ViewMissions, Ct));
        Assert.Equal(SignInOutcome.InvalidCredentials, (await other.Authentication.SignInAsync("operator", "operator passphrase 1", Ct)).Outcome);
        var signIn = await other.Authentication.SignInAsync("operator", "fresh temporary 1", Ct);
        Assert.True(signIn.Succeeded);
        Assert.True(signIn.MustChangePassword);
        Assert.Equal(1L, await h.Db.ScalarAsync($"SELECT count(*) FROM audit_events WHERE event_type = '{SecurityEventTypes.PasswordReset}';"));
    }

    [Fact]
    public async Task Password_reset_applies_the_password_policy_and_needs_permission()
    {
        await using var h = await SecurityHarness.CreateAsync();
        await h.SignInAdminAsync();
        var (id, desk) = await h.CreateReadyUserAsync("planner", UserRole.Planner, "planner passphrase 1");

        await Assert.ThrowsAsync<DomainValidationException>(() => h.Desk.Users.ResetPasswordAsync(id, "short", Ct));
        var denied = await Assert.ThrowsAsync<AuthorizationDeniedException>(() => desk.Users.ResetPasswordAsync(id, "fresh temporary 1", Ct));
        Assert.Equal(DenialReason.MissingPermission, denied.Reason);
    }

    [Fact]
    public async Task Resetting_your_own_password_keeps_your_session_but_asks_for_a_new_password()
    {
        await using var h = await SecurityHarness.CreateAsync();
        await h.SignInAdminAsync();
        await h.Desk.Users.ResetPasswordAsync(h.Desk.Session.Current!.UserId, "fresh temporary 1", Ct);

        Assert.NotNull(h.Desk.Session.Current);
        var denied = await Assert.ThrowsAsync<AuthorizationDeniedException>(() => h.Desk.Authorization.RequireAsync(Permission.ViewMissions, Ct));
        Assert.Equal(DenialReason.PasswordChangeRequired, denied.Reason);
        Assert.True((await h.Desk.Authentication.ChangeOwnPasswordAsync("fresh temporary 1", "my own passphrase 2", Ct)).Succeeded);
        await h.Desk.Authorization.RequireAsync(Permission.ViewMissions, Ct);
    }

    [Fact]
    public async Task Manual_lock_blocks_actions_until_unlocked()
    {
        await using var h = await SecurityHarness.CreateAsync();
        await h.SignInAdminAsync();

        await h.Desk.Authentication.LockAsync(Ct);
        var denied = await Assert.ThrowsAsync<AuthorizationDeniedException>(() => h.Desk.Authorization.RequireAsync(Permission.ViewMissions, Ct));
        Assert.Equal(DenialReason.SessionLocked, denied.Reason);

        // Locking twice is harmless and audited once.
        await h.Desk.Authentication.LockAsync(Ct);
        Assert.Equal(1L, await h.Db.ScalarAsync($"SELECT count(*) FROM audit_events WHERE event_type = '{SecurityEventTypes.SessionLocked}';"));

        Assert.True((await h.Desk.Authentication.UnlockAsync(AdminPassword, Ct)).Succeeded);
        await h.Desk.Authorization.RequireAsync(Permission.ViewMissions, Ct);
    }

    [Fact]
    public async Task Lock_and_exit_without_a_session_do_nothing()
    {
        await using var h = await SecurityHarness.CreateAsync();
        await h.Desk.Authentication.LockAsync(Ct);
        await h.Desk.Authentication.EndSessionOnExitAsync(Ct);
        await h.Desk.Authentication.RecordActivityAsync(Ct);
        Assert.Equal(SignInOutcome.InvalidCredentials, (await h.Desk.Authentication.UnlockAsync(AdminPassword, Ct)).Outcome);
        Assert.Equal(SessionState.SignedOut, await h.Desk.Authentication.CheckSessionAsync(Ct));
    }

    [Fact]
    public async Task Wrong_passwords_on_the_lock_screen_count_toward_lockout()
    {
        await using var h = await SecurityHarness.CreateAsync();
        await h.SignInAdminAsync();
        await h.Desk.Authentication.LockAsync(Ct);

        SignInResult last = default!;
        for (var i = 0; i < 5; i++)
        {
            last = await h.Desk.Authentication.UnlockAsync("wrong password here", Ct);
        }

        Assert.Equal(SignInOutcome.LockedOut, last.Outcome);
        Assert.Equal(SignInOutcome.LockedOut, (await h.Desk.Authentication.UnlockAsync(AdminPassword, Ct)).Outcome);
        h.Clock.Advance(TimeSpan.FromMinutes(1));
        Assert.True((await h.Desk.Authentication.UnlockAsync(AdminPassword, Ct)).Succeeded);
    }

    [Fact]
    public async Task A_user_deactivated_while_locked_cannot_unlock()
    {
        await using var h = await SecurityHarness.CreateAsync();
        await h.SignInAdminAsync();
        var (id, desk) = await h.CreateReadyUserAsync("viewer", UserRole.Viewer, "viewer passphrase 1");
        await desk.Authentication.LockAsync(Ct);

        await h.Desk.Users.DeactivateAsync(id, Ct);

        var result = await desk.Authentication.UnlockAsync("viewer passphrase 1", Ct);
        Assert.False(result.Succeeded);
        Assert.Null(desk.Session.Current);
    }

    [Fact]
    public async Task Unlock_after_the_absolute_timeout_signs_out()
    {
        await using var h = await SecurityHarness.CreateAsync();
        await h.SignInAdminAsync();
        await h.Desk.Authentication.LockAsync(Ct);
        h.Clock.Advance(TimeSpan.FromHours(13));

        Assert.Equal(SignInOutcome.InvalidCredentials, (await h.Desk.Authentication.UnlockAsync(AdminPassword, Ct)).Outcome);
        Assert.Null(h.Desk.Session.Current);
    }

    [Fact]
    public async Task Exit_ends_the_session_with_the_application_closed_reason()
    {
        await using var h = await SecurityHarness.CreateAsync();
        await h.SignInAdminAsync();
        await h.Desk.Authentication.EndSessionOnExitAsync(Ct);

        Assert.Null(h.Desk.Session.Current);
        Assert.Equal("ApplicationClosed", await h.Db.ScalarAsync("SELECT end_reason FROM user_sessions;"));
        Assert.Equal(0, await h.NewDesk().Authentication.CloseOrphanedSessionsAsync(Ct));
    }

    [Fact]
    public async Task Changing_to_the_same_password_or_with_a_wrong_current_one_is_refused()
    {
        await using var h = await SecurityHarness.CreateAsync();
        await h.SignInAdminAsync();

        Assert.False((await h.Desk.Authentication.ChangeOwnPasswordAsync(AdminPassword, AdminPassword, Ct)).Succeeded);
        Assert.False((await h.Desk.Authentication.ChangeOwnPasswordAsync("not my password", "brand new passphrase", Ct)).Succeeded);
        Assert.True((await h.Desk.Authentication.ChangeOwnPasswordAsync(AdminPassword, "brand new passphrase", Ct)).Succeeded);
        Assert.True((await h.NewDesk().Authentication.SignInAsync(AdminName, "brand new passphrase", Ct)).Succeeded);
    }

    [Fact]
    public async Task Another_administrator_can_be_demoted_and_reactivation_is_idempotent()
    {
        await using var h = await SecurityHarness.CreateAsync();
        await h.SignInAdminAsync();
        var (id, _) = await h.CreateReadyUserAsync("second", UserRole.Administrator, "second passphrase 1");

        await h.Desk.Users.ChangeRoleAsync(id, UserRole.Administrator, Ct); // no change, no audit
        await h.Desk.Users.ChangeRoleAsync(id, UserRole.Analyst, Ct);
        await h.Desk.Users.ReactivateAsync(id, Ct); // already active
        await h.Desk.Users.DeactivateAsync(id, Ct);
        await h.Desk.Users.DeactivateAsync(id, Ct); // already inactive

        Assert.Equal("Analyst", await h.Db.ScalarAsync($"SELECT role FROM users WHERE username = 'second';"));
        Assert.Equal(1L, await h.Db.ScalarAsync("SELECT count(*) FROM audit_events WHERE event_type = 'user.role_changed';"));
        Assert.Equal(1L, await h.Db.ScalarAsync("SELECT count(*) FROM audit_events WHERE event_type = 'user.deactivated';"));
    }

    [Fact]
    public async Task Unknown_users_are_reported_not_ignored()
    {
        await using var h = await SecurityHarness.CreateAsync();
        await h.SignInAdminAsync();
        await Assert.ThrowsAnyAsync<Exception>(() => h.Desk.Users.ResetPasswordAsync(Guid.NewGuid(), "fresh temporary 1", Ct));
        await Assert.ThrowsAnyAsync<Exception>(() => h.Desk.Users.DeactivateAsync(Guid.NewGuid(), Ct));
    }
}

using TrigunAeroOS.Application.Abstractions.Persistence;
using TrigunAeroOS.Application.Security;
using TrigunAeroOS.Application.Settings;
using TrigunAeroOS.Domain.Security;
using TrigunAeroOS.Domain.Users;

namespace TrigunAeroOS.Infrastructure.Tests.Security;

/// <summary>The owner's "no password for now" mode (2026-12-10): the app opens as the local administrator.</summary>
public sealed class AutomaticSignInTests
{
    private static readonly CancellationToken Ct = CancellationToken.None;

    [Fact]
    public async Task On_an_empty_database_it_creates_the_local_administrator_and_signs_in()
    {
        await using var h = await SecurityHarness.CreateAsync(withAdmin: false);

        var result = await h.Desk.Authentication.SignInAutomaticallyAsync(Ct);

        Assert.True(result.Succeeded);
        Assert.Equal(AuthenticationService.LocalAdministratorUsername, result.Principal!.Username);
        Assert.Equal(UserRole.Administrator, result.Principal.Role);
        Assert.Equal(SessionState.Active, await h.Desk.Authentication.CheckSessionAsync(Ct));
        await h.Desk.Authorization.RequireAsync(Permission.ManageUsers, Ct);

        // Nobody knows its password, so it cannot be used through the password screen.
        Assert.False((await h.NewDesk().Authentication.SignInAsync(AuthenticationService.LocalAdministratorUsername, "", Ct)).Succeeded);
        var audit = await h.Desk.Audit.ListAsync(DateTimeOffset.MinValue.AddYears(1), DateTimeOffset.MaxValue.AddYears(-1), PageRequest.First(), Ct);
        Assert.Contains(audit, e => e.EventType == SecurityEventTypes.LocalAdministratorCreated);
        Assert.Contains(audit, e => e.EventType == SecurityEventTypes.SignedIn && e.DetailsJson!.Contains("automatic", StringComparison.Ordinal));
    }

    [Fact]
    public async Task Each_start_reuses_the_same_account_and_ends_the_previous_session()
    {
        await using var h = await SecurityHarness.CreateAsync(withAdmin: false);
        var first = await h.Desk.Authentication.SignInAutomaticallyAsync(Ct);
        var second = await h.Desk.Authentication.SignInAutomaticallyAsync(Ct);

        Assert.Equal(first.Principal!.UserId, second.Principal!.UserId);
        Assert.NotEqual(first.Principal.SessionId, second.Principal.SessionId);
        Assert.Single(await h.Desk.Users.ListAsync(PageRequest.First(), Ct));
    }

    [Fact]
    public async Task When_accounts_already_exist_it_uses_the_oldest_active_administrator()
    {
        await using var h = await SecurityHarness.CreateAsync();
        await h.SignInAdminAsync();
        await h.Desk.Users.CreateUserAsync("planner", "Planner", UserRole.Planner, "temporary password 1", Ct);

        var desk = h.NewDesk();
        var result = await desk.Authentication.SignInAutomaticallyAsync(Ct);

        Assert.True(result.Succeeded);
        Assert.Equal(SecurityHarness.AdminName, result.Principal!.Username);
    }

    [Fact]
    public async Task It_is_refused_when_settings_ask_for_passwords()
    {
        await using var h = await SecurityHarness.CreateAsync(withAdmin: false);
        var desk = h.NewDesk(new AppSettings { Security = { SignInMode = SignInMode.Password } });

        await Assert.ThrowsAsync<AuthorizationDeniedException>(() => desk.Authentication.SignInAutomaticallyAsync(Ct));
        Assert.Null(desk.Session.Current);
    }
}

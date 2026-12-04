using CommunityToolkit.Mvvm.ComponentModel;
using Microsoft.Extensions.Logging;
using TrigunAeroOS.Application.Abstractions.Persistence;
using TrigunAeroOS.Application.Diagnostics;
using TrigunAeroOS.Application.Security;
using TrigunAeroOS.Application.Users;
using TrigunAeroOS.Desktop.ViewModels.Pages;

namespace TrigunAeroOS.Desktop.ViewModels;

/// <summary>
/// View model for the minimal engineering shell. It shows one page at a time (first-run setup,
/// sign-in, change password, lock, home, users) and watches the session timeouts. It exposes no
/// vehicle, mission or flight commands. Layout and styling wait for the UI/UX specification.
/// </summary>
public sealed partial class ShellViewModel : ObservableObject
{
    /// <summary>Activity is written to the database at most this often, not on every key press.</summary>
    private static readonly TimeSpan ActivityWriteInterval = TimeSpan.FromSeconds(30);

    private readonly AuthenticationService _authentication;
    private readonly FirstRunSetupService _setup;
    private readonly UserAdministrationService _users;
    private readonly ISessionContext _session;
    private readonly TimeProvider _time;
    private readonly ILogger<ShellViewModel> _logger;
    private DateTimeOffset _lastActivityWrite = DateTimeOffset.MinValue;
    private bool _checking;

    public ShellViewModel(
        IApplicationInfoProvider applicationInfoProvider,
        AuthenticationService authentication,
        FirstRunSetupService setup,
        UserAdministrationService users,
        ISessionContext session,
        TimeProvider time,
        ILogger<ShellViewModel> logger)
    {
        ArgumentNullException.ThrowIfNull(applicationInfoProvider);
        _authentication = authentication;
        _setup = setup;
        _users = users;
        _session = session;
        _time = time;
        _logger = logger;

        var info = applicationInfoProvider.GetApplicationInfo();
        Title = info.ProductName;
        Version = info.Version;
        EnvironmentName = info.EnvironmentName;
        RuntimeVersion = info.RuntimeVersion;
    }

    public string Title { get; }

    public string Version { get; }

    public string EnvironmentName { get; }

    public string RuntimeVersion { get; }

    [ObservableProperty]
    public partial PageViewModel? CurrentPage { get; set; }

    /// <summary>Chooses the first page: setup when there are no users yet, otherwise sign-in.</summary>
    public async Task InitializeAsync()
    {
        if (await _setup.IsSetupRequiredAsync(CancellationToken.None).ConfigureAwait(true))
        {
            CurrentPage = new FirstRunViewModel(this, _setup, _logger);
        }
        else
        {
            ShowSignIn();
        }
    }

    public void ShowSignIn(string? message = null) => CurrentPage = new SignInViewModel(this, _authentication, _logger, message);

    public void ShowHome(string? message = null)
    {
        if (_session.Current is { } principal)
        {
            CurrentPage = new HomeViewModel(this, _authentication, principal, _logger, message);
        }
        else
        {
            ShowSignIn();
        }
    }

    public void ShowChangePassword(bool required) => CurrentPage = new ChangePasswordViewModel(this, _authentication, _logger, required);

    public void ShowLock() => CurrentPage = new LockViewModel(this, _authentication, _session, _logger);

    public async Task ShowUsersAsync()
    {
        var page = new UsersViewModel(this, _users, _logger);
        CurrentPage = page;
        await page.LoadAsync().ConfigureAwait(true);
    }

    public async Task SignOutAsync()
    {
        try
        {
            await _authentication.SignOutAsync(CancellationToken.None).ConfigureAwait(true);
        }
        catch (PersistenceException ex)
        {
            // The in-memory session is cleared regardless; the startup scan closes the row later.
            DesktopLog.SessionCheckFailed(_logger, ex);
        }

        ShowSignIn("You have signed out.");
    }

    /// <summary>Called on a timer: applies the idle lock and the absolute timeout.</summary>
    public async Task CheckSessionAsync()
    {
        if (_checking || CurrentPage is FirstRunViewModel or SignInViewModel or LockViewModel)
        {
            return;
        }

        _checking = true;
        try
        {
            switch (await _authentication.CheckSessionAsync(CancellationToken.None).ConfigureAwait(true))
            {
                case SessionState.Locked:
                    ShowLock();
                    break;
                case SessionState.SignedOut:
                    ShowSignIn("Your session has ended. Please sign in again.");
                    break;
            }
        }
        catch (PersistenceException ex)
        {
            DesktopLog.SessionCheckFailed(_logger, ex);
        }
        finally
        {
            _checking = false;
        }
    }

    /// <summary>Called on keyboard or mouse input. Restarts the idle timer, throttled.</summary>
    public async Task NotifyUserActivityAsync()
    {
        var now = _time.GetUtcNow();
        if (_session.Current is null || CurrentPage is LockViewModel || now - _lastActivityWrite < ActivityWriteInterval)
        {
            return;
        }

        _lastActivityWrite = now;
        try
        {
            await _authentication.RecordActivityAsync(CancellationToken.None).ConfigureAwait(true);
        }
        catch (PersistenceException ex)
        {
            DesktopLog.SessionCheckFailed(_logger, ex);
        }
    }
}

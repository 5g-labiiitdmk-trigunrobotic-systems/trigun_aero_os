using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Microsoft.Extensions.Logging;
using TrigunAeroOS.Application.Abstractions.Files;
using TrigunAeroOS.Application.Abstractions.Persistence;
using TrigunAeroOS.Application.Diagnostics;
using TrigunAeroOS.Application.Security;
using TrigunAeroOS.Application.Settings;
using TrigunAeroOS.Desktop.Themes;
using TrigunAeroOS.Desktop.ViewModels.Pages;

namespace TrigunAeroOS.Desktop.ViewModels;

/// <summary>The main menu entries, in the order of the owner's mockup (2026-12-10).</summary>
public enum Section
{
    MissionControl,
    MissionPlanner,
    FlightOperations,
    LiveFeed,
    Fleet,
    DataAndMedia,
    Analytics,
    Geofence,
    SystemSettings,
}

/// <summary>One entry in the navigation rail. <see cref="Icon"/> names a line icon in Themes/Icons.xaml.</summary>
public sealed record NavItem(Section Section, string Title, string Icon);

/// <summary>
/// The application shell: side menu, header status, status bar and the current page. With
/// automatic sign-in (the owner's choice for now) it opens straight onto Mission Control as the
/// local administrator. With password sign-in it shows the Phase 3 screens first.
/// </summary>
public sealed partial class ShellViewModel : ObservableObject
{
    /// <summary>Activity is written to the database at most this often, not on every key press.</summary>
    private static readonly TimeSpan ActivityWriteInterval = TimeSpan.FromSeconds(30);

    private readonly DesktopServices _services;
    private bool _gamepadBusy;
    private readonly ILogger<ShellViewModel> _logger;
    private readonly bool _automatic;
    private DateTimeOffset _lastActivityWrite = DateTimeOffset.MinValue;
    private bool _checking;
    private int _ticks;

    public ShellViewModel(IApplicationInfoProvider applicationInfoProvider, DesktopServices services, ILogger<ShellViewModel> logger)
    {
        ArgumentNullException.ThrowIfNull(applicationInfoProvider);
        ArgumentNullException.ThrowIfNull(services);
        _services = services;
        _logger = logger;
        _automatic = (services.Settings.Value.Security ?? new SecuritySettings()).SignInMode == SignInMode.Automatic;
        Live = new LiveStatusViewModel(services);
        Basemap = new MapBasemap(services.MapTiles, services.Preferences);

        var info = applicationInfoProvider.GetApplicationInfo();
        Title = info.ProductName;
        Version = info.Version;
        EnvironmentName = info.EnvironmentName;
        RuntimeVersion = info.RuntimeVersion;
        MainNavigation = [.. Navigation.Where(n => n.Section != Section.SystemSettings)];
        SettingsNavigation = Navigation.First(n => n.Section == Section.SystemSettings);

        // The person's own display choices (dark is the design's default).
        ThemeChoice = ThemeManager.Parse(services.Preferences.Read(UserPreferenceKeys.Theme));
        IsRailCollapsed = string.Equals(services.Preferences.Read(UserPreferenceKeys.NavigationRail), "Collapsed", StringComparison.Ordinal);
        UtcText = services.Time.GetUtcNow().ToString("HH:mm:ss", System.Globalization.CultureInfo.InvariantCulture);
    }

    public string Title { get; }

    public string Version { get; }

    public string EnvironmentName { get; }

    public string RuntimeVersion { get; }

    public LiveStatusViewModel Live { get; }

    /// <summary>The background of every map: plain or the street map (ADR-0018).</summary>
    public MapBasemap Basemap { get; }

    public IReadOnlyList<NavItem> Navigation { get; } =
    [
        new(Section.MissionControl, "Mission Control", "MissionControl"),
        new(Section.MissionPlanner, "Mission Planner", "MissionPlanner"),
        new(Section.FlightOperations, "Flight Operations", "FlightOperations"),
        new(Section.LiveFeed, "Live Feed", "LiveFeed"),
        new(Section.Fleet, "Fleet", "Fleet"),
        new(Section.DataAndMedia, "Data & Media", "DataMedia"),
        new(Section.Analytics, "Analytics", "Analytics"),
        new(Section.Geofence, "Geofence", "Geofence"),
        new(Section.SystemSettings, "Settings", "Settings"),
    ];

    /// <summary>The rail's upper list; Settings sits apart at the foot of the rail, as in the design.</summary>
    public IReadOnlyList<NavItem> MainNavigation { get; }

    public NavItem SettingsNavigation { get; }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(SelectedMainNavigation), nameof(IsSettingsSelected))]
    public partial NavItem? SelectedNavigation { get; set; }

    /// <summary>The upper list's selection: empty while Settings is open. Clearing it never navigates.</summary>
    public NavItem? SelectedMainNavigation
    {
        get => SelectedNavigation is { Section: not Section.SystemSettings } item ? item : null;
        set
        {
            if (value is not null)
            {
                SelectedNavigation = value;
            }
        }
    }

    public bool IsSettingsSelected => SelectedNavigation?.Section == Section.SystemSettings;

    /// <summary>Rail at 48 px (icons only) instead of 168 px. Kept per Windows user.</summary>
    [ObservableProperty]
    public partial bool IsRailCollapsed { get; set; }

    /// <summary>The theme the person chose in Settings.</summary>
    public ThemeChoice ThemeChoice { get; private set; }

    /// <summary>UTC clock in the status strip, updated on every tick.</summary>
    [ObservableProperty]
    public partial string UtcText { get; set; }

    [ObservableProperty]
    public partial PageViewModel? CurrentPage { get; set; }

    /// <summary>True once someone is signed in; the menu and status bars are hidden until then.</summary>
    [ObservableProperty]
    public partial bool IsSignedIn { get; set; }

    /// <summary>Name and role of the signed-in user, shown as the user chip's tooltip.</summary>
    [ObservableProperty]
    public partial string UserText { get; set; } = string.Empty;

    /// <summary>Short name shown on the header's user chip.</summary>
    [ObservableProperty]
    public partial string UserName { get; set; } = string.Empty;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasWarnings))]
    public partial int WarningCount { get; set; }

    public bool HasWarnings => WarningCount > 0;

    [ObservableProperty]
    public partial string WarningsText { get; set; } = "No warnings";

    public bool UsesPasswords => !_automatic;

    /// <summary>Shows the chosen palette and remembers the choice for this Windows user.</summary>
    public bool SetTheme(ThemeChoice choice)
    {
        ThemeChoice = choice;
        ApplyTheme();
        OnPropertyChanged(nameof(ThemeChoice));
        return _services.Preferences.Write(UserPreferenceKeys.Theme, choice.ToString());
    }

    /// <summary>Shows the palette for the stored choice. The window calls it once it has loaded.</summary>
    public void ApplyTheme() => ThemeManager.Apply(ThemeChoice);

    [RelayCommand]
    private void ToggleRail() => IsRailCollapsed = !IsRailCollapsed;

    partial void OnIsRailCollapsedChanged(bool value) =>
        _services.Preferences.Write(UserPreferenceKeys.NavigationRail, value ? "Collapsed" : "Expanded");

    [RelayCommand]
    private Task OpenSettingsAsync() => NavigateAsync(Section.SystemSettings);

    internal DesktopServices Services => _services;

    internal ILogger Logger => _logger;

    /// <summary>Signs in automatically when settings say so, otherwise shows setup or sign-in.</summary>
    public async Task InitializeAsync()
    {
        if (_automatic)
        {
            await SignInAutomaticallyAsync().ConfigureAwait(true);
        }
        else if (await _services.Setup.IsSetupRequiredAsync(CancellationToken.None).ConfigureAwait(true))
        {
            CurrentPage = new FirstRunViewModel(this, _services.Setup, _logger);
        }
        else
        {
            ShowSignIn();
        }
    }

    partial void OnSelectedNavigationChanged(NavItem? value)
    {
        if (value is not null)
        {
            _ = NavigateAsync(value.Section);
        }
    }

    public async Task NavigateAsync(Section section)
    {
        if (_services.Session.Current is null)
        {
            return;
        }

        if (CurrentPage is IDisposable old)
        {
            old.Dispose();
        }

        PageViewModel page = section switch
        {
            Section.MissionControl => new MissionControlViewModel(this),
            Section.MissionPlanner => new MissionPlannerViewModel(this),
            Section.FlightOperations => new FlightOperationsViewModel(this),
            Section.LiveFeed => new LiveFeedViewModel(this),
            Section.Fleet => new FleetViewModel(this),
            Section.DataAndMedia => new DataMediaViewModel(this),
            Section.Analytics => new AnalyticsViewModel(this),
            Section.Geofence => new GeofenceViewModel(this),
            _ => new SystemSettingsViewModel(this),
        };
        CurrentPage = page;
        if (SelectedNavigation?.Section != section)
        {
            SelectedNavigation = Navigation.First(n => n.Section == section);
        }

        await page.LoadAsync().ConfigureAwait(true);
    }

    public void ShowSignIn(string? message = null)
    {
        if (_automatic)
        {
            _ = SignInAutomaticallyAsync();
            return;
        }

        SetSignedOut();
        CurrentPage = new SignInViewModel(this, _services.Authentication, _logger, message);
    }

    /// <summary>After a successful sign-in, password change or unlock.</summary>
    public void ShowHome(string? message = null)
    {
        if (_services.Session.Current is { } principal)
        {
            IsSignedIn = true;
            UserText = principal.DisplayName + " · " + principal.Role;
            UserName = principal.DisplayName;
            _ = NavigateAsync(Section.MissionControl);
            _ = message;
        }
        else
        {
            ShowSignIn();
        }
    }

    public void ShowChangePassword(bool required)
    {
        if (!_automatic)
        {
            CurrentPage = new ChangePasswordViewModel(this, _services.Authentication, _logger, required);
        }
    }

    public void ShowLock()
    {
        if (_automatic)
        {
            _ = SignInAutomaticallyAsync();
            return;
        }

        SetSignedOut();
        CurrentPage = new LockViewModel(this, _services.Authentication, _services.Session, _logger);
    }

    public async Task ShowUsersAsync()
    {
        var page = new UsersViewModel(this, _services.Users, _logger);
        CurrentPage = page;
        await page.LoadAsync().ConfigureAwait(true);
    }

    [RelayCommand]
    public async Task SignOutAsync()
    {
        try
        {
            await _services.Authentication.SignOutAsync(CancellationToken.None).ConfigureAwait(true);
        }
        catch (PersistenceException ex)
        {
            // The in-memory session is cleared regardless; the startup scan closes the row later.
            DesktopLog.SessionCheckFailed(_logger, ex);
        }

        ShowSignIn("You have signed out.");
    }

    /// <summary>
    /// Called about twenty times a second by the window: reads the gamepad and flies the
    /// controllable simulator with it (ADR-0017). Does nothing unless that simulator is the live
    /// link, so the controller can never act on a real vehicle.
    /// </summary>
    public async Task PollGamepadAsync()
    {
        if (_gamepadBusy || !IsSignedIn || !_services.SimulatorControl.IsAvailable)
        {
            return;
        }

        // A command writes an audit row; the next tick must not start while that is in progress.
        _gamepadBusy = true;
        try
        {
            var result = await _services.Gamepad.PollAsync(CancellationToken.None).ConfigureAwait(true);
            if (result is not null && CurrentPage is MissionControlViewModel missionControl)
            {
                missionControl.Message = result.Message;
                missionControl.Refresh();
            }
        }
        catch (Exception ex) when (ex is AuthorizationDeniedException or PersistenceException)
        {
            if (CurrentPage is { } page)
            {
                page.Message = ex is AuthorizationDeniedException
                    ? "Your role may not fly the simulator."
                    : "The simulator command was not recorded in the audit log, so it was not confirmed. See the log for details.";
            }

            DesktopLog.GamepadCommandFailed(_logger, ex);
        }
        finally
        {
            _gamepadBusy = false;
        }
    }

    /// <summary>Called twice a second by the window. Live values come from memory only.</summary>
    public async Task TickAsync()
    {
        UtcText = _services.Time.GetUtcNow().ToString("HH:mm:ss", System.Globalization.CultureInfo.InvariantCulture);
        if (!IsSignedIn)
        {
            return;
        }

        Live.Refresh();
        if (CurrentPage is ILivePage live)
        {
            live.Refresh();
        }

        // Disk and database facts change slowly: every 10 seconds is enough.
        if (_ticks++ % 20 == 0)
        {
            await RefreshDiagnosticsAsync().ConfigureAwait(true);
        }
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
            switch (await _services.Authentication.CheckSessionAsync(CancellationToken.None).ConfigureAwait(true))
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
        var now = _services.Time.GetUtcNow();
        if (_services.Session.Current is null || CurrentPage is LockViewModel || now - _lastActivityWrite < ActivityWriteInterval)
        {
            return;
        }

        _lastActivityWrite = now;
        try
        {
            await _services.Authentication.RecordActivityAsync(CancellationToken.None).ConfigureAwait(true);
        }
        catch (PersistenceException ex)
        {
            DesktopLog.SessionCheckFailed(_logger, ex);
        }
    }

    private async Task SignInAutomaticallyAsync()
    {
        try
        {
            var result = await _services.Authentication.SignInAutomaticallyAsync(CancellationToken.None).ConfigureAwait(true);
            if (result.Succeeded)
            {
                ShowHome();
                return;
            }

            SetSignedOut();
            CurrentPage = new NoticeViewModel(this, "No administrator account is available to open the application with. Ask an administrator to reactivate one, or switch Security:SignInMode to Password.");
        }
        catch (PersistenceException ex)
        {
            DesktopLog.SessionCheckFailed(_logger, ex);
            SetSignedOut();
            CurrentPage = new NoticeViewModel(this, "The application could not open its user account. Details are in the log.");
        }
    }

    private void SetSignedOut()
    {
        if (CurrentPage is IDisposable old)
        {
            old.Dispose();
        }

        IsSignedIn = false;
        UserText = string.Empty;
        UserName = string.Empty;
    }

    private async Task RefreshDiagnosticsAsync()
    {
        try
        {
            var snapshot = await _services.Diagnostics.GetSnapshotAsync(CancellationToken.None).ConfigureAwait(true);
            Live.SetStorage(snapshot.Storage.FreeBytesOnDataDrive);
            WarningCount = snapshot.Warnings.Count;
            WarningsText = snapshot.Warnings.Count == 0 ? "No warnings" : string.Join("\n", snapshot.Warnings.Select(w => w.Message));
        }
        catch (Exception ex) when (ex is PersistenceException or AuthorizationDeniedException)
        {
            // Diagnostics are informative; a role without ViewDiagnostics simply sees no count.
            WarningCount = 0;
            WarningsText = "Diagnostics are not available for this role.";
            DesktopLog.SessionCheckFailed(_logger, ex);
        }
    }
}

/// <summary>A page that refreshes from the live picture on every shell tick.</summary>
public interface ILivePage
{
    void Refresh();
}

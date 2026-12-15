using System.Collections.ObjectModel;
using System.Globalization;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using TrigunAeroOS.Application.Abstractions.Persistence;
using TrigunAeroOS.Desktop.Presentation;
using TrigunAeroOS.Desktop.Themes;
using TrigunAeroOS.Domain.Audit;
using TrigunAeroOS.Domain.Users;

namespace TrigunAeroOS.Desktop.ViewModels.Pages;

/// <summary>Diagnostics, the audit trail, users and information about this installation.</summary>
public sealed partial class SystemSettingsViewModel(ShellViewModel shell) : PageViewModel(shell, shell.Logger)
{
    public ObservableCollection<StatusItem> Health { get; } = [];

    public ObservableCollection<StatusItem> Warnings { get; } = [];

    public ObservableCollection<AuditEvent> AuditEvents { get; } = [];

    [ObservableProperty]
    public partial string AuditFilter { get; set; } = string.Empty;

    public string About => string.Create(CultureInfo.CurrentCulture, $"{Shell.Title} {Shell.Version} · {Shell.EnvironmentName} · {Shell.RuntimeVersion}");

    public string SignInNote => Shell.UsesPasswords
        ? "Sign-in uses passwords. Each person has their own account."
        : "Sign-in is automatic: the application opens as the local administrator on this PC. Every action is still checked against that account's permissions and recorded in the audit trail. Set Security:SignInMode to Password to require passwords.";

    public bool UsesPasswords => Shell.UsesPasswords;

    /// <summary>Theme radio buttons. Setting one applies the palette at once and keeps it for this Windows user.</summary>
    public bool IsDarkTheme
    {
        get => Shell.ThemeChoice == ThemeChoice.Dark;
        set => ChooseTheme(value, ThemeChoice.Dark);
    }

    public bool IsLightTheme
    {
        get => Shell.ThemeChoice == ThemeChoice.Light;
        set => ChooseTheme(value, ThemeChoice.Light);
    }

    public bool IsSystemTheme
    {
        get => Shell.ThemeChoice == ThemeChoice.System;
        set => ChooseTheme(value, ThemeChoice.System);
    }

    public bool IsRailExpanded
    {
        get => !Shell.IsRailCollapsed;
        set
        {
            if (value)
            {
                Shell.IsRailCollapsed = false;
                OnPropertyChanged(nameof(IsRailCollapsed));
            }
        }
    }

    public bool IsRailCollapsed
    {
        get => Shell.IsRailCollapsed;
        set
        {
            if (value)
            {
                Shell.IsRailCollapsed = true;
                OnPropertyChanged(nameof(IsRailExpanded));
            }
        }
    }

    private void ChooseTheme(bool selected, ThemeChoice choice)
    {
        if (!selected || Shell.ThemeChoice == choice)
        {
            return;
        }

        Message = Shell.SetTheme(choice) ? null : "The theme changed, but it could not be saved for next time.";
        OnPropertyChanged(nameof(IsDarkTheme));
        OnPropertyChanged(nameof(IsLightTheme));
        OnPropertyChanged(nameof(IsSystemTheme));
    }

    public bool CanManageUsers => Services.Session.Current?.Role == UserRole.Administrator;

    public override Task LoadAsync() => RunAsync(async () =>
    {
        await LoadDiagnosticsAsync().ConfigureAwait(true);
        await LoadAuditAsync().ConfigureAwait(true);
    });

    [RelayCommand]
    private Task RefreshAsync() => LoadAsync();

    [RelayCommand]
    private Task SearchAuditAsync() => RunAsync(LoadAuditAsync);

    [RelayCommand]
    private Task ManageUsersAsync() => Shell.ShowUsersAsync();

    [RelayCommand]
    private void ChangePassword() => Shell.ShowChangePassword(required: false);

    [RelayCommand]
    private Task LockAsync() => RunAsync(async () =>
    {
        await Services.Authentication.LockAsync(None).ConfigureAwait(true);
        Shell.ShowLock();
    });

    private async Task LoadDiagnosticsAsync()
    {
        var d = await Services.Diagnostics.GetSnapshotAsync(None).ConfigureAwait(true);
        Health.Clear();
        Health.Add(new("Telemetry", $"{d.TelemetryState}, {d.TelemetryHealth}", Tone.Neutral));
        Health.Add(new("Samples received", d.TelemetryCounters.Samples.ToString(CultureInfo.CurrentCulture), Tone.Neutral));
        Health.Add(new("Recorder", $"{d.Recorder.State}, {d.Recorder.RecordsWritten} saved, {d.Recorder.RecordsDropped} dropped", Tone.Neutral));
        Health.Add(new("Video", d.Video.State.ToString(), Tone.Neutral));
        Health.Add(new("Database size", Display.Bytes(d.Storage.DatabaseBytes), Tone.Neutral));
        Health.Add(new("Free disk space", Display.Bytes(d.Storage.FreeBytesOnDataDrive), Tone.Neutral));
        foreach (var (status, count) in d.SessionsNeedingAttention)
        {
            Health.Add(new($"{status} sessions", count.ToString(CultureInfo.CurrentCulture), count > 0 ? Tone.Warning : Tone.Neutral));
        }

        Warnings.Clear();
        foreach (var w in d.Warnings)
        {
            Warnings.Add(new(w.Code, w.Message, Tone.Warning));
        }
    }

    private async Task LoadAuditAsync()
    {
        AuditEvents.Clear();
        if (Services.Session.Current?.Role != UserRole.Administrator)
        {
            return;
        }

        var now = Services.Time.GetUtcNow();
        var query = new AuditQuery(now.AddDays(-30), now.AddMinutes(1))
        {
            EventTypePrefix = string.IsNullOrWhiteSpace(AuditFilter) ? null : AuditFilter.Trim(),
        };
        foreach (var e in await Services.Audit.SearchAsync(query, PageRequest.First(200), None).ConfigureAwait(true))
        {
            AuditEvents.Add(e);
        }
    }
}

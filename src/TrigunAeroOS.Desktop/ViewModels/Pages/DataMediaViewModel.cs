using System.Collections.ObjectModel;
using System.Globalization;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using TrigunAeroOS.Application.Abstractions.Persistence;
using TrigunAeroOS.Application.FlightLogs;
using TrigunAeroOS.Application.Replay;
using TrigunAeroOS.Desktop.Presentation;
using TrigunAeroOS.Domain.FlightSessions;
using TrigunAeroOS.Domain.Media;

namespace TrigunAeroOS.Desktop.ViewModels.Pages;

/// <summary>A session row with its numbers already formatted.</summary>
public sealed record SessionRow(FlightSession Session)
{
    public string Started => Display.LocalTime(Session.StartedAtUtc);

    public string Status => Session.HasGaps ? $"{Session.Status} (gaps)" : Session.Status.ToString();

    public string Records => Session.RecordCount.ToString(CultureInfo.CurrentCulture);

    public string Duration => Display.Duration(Session.EndedAtUtc - Session.StartedAtUtc);
}

/// <summary>
/// Flight history, export with checksum verification, replay and attached media. Replay only
/// plays stored data: it has no connection to any vehicle (ADR-0011).
/// </summary>
public sealed partial class DataMediaViewModel(ShellViewModel shell) : PageViewModel(shell, shell.Logger), ILivePage, IDisposable
{
    private SessionReplay? _replay;
    private CancellationTokenSource? _replayStop;
    private string? _lastExport;

    public ObservableCollection<SessionRow> Sessions { get; } = [];

    public ObservableCollection<MediaFile> Media { get; } = [];

    public IReadOnlyList<double> Speeds { get; } = [0.5, 1, 2, 4, 8, 16, 32, 64];

    [ObservableProperty]
    public partial SessionRow? SelectedSession { get; set; }

    [ObservableProperty]
    public partial double ReplaySpeed { get; set; } = 1;

    [ObservableProperty]
    public partial string ReplayText { get; set; } = "No replay open";

    [ObservableProperty]
    public partial string MediaPath { get; set; } = string.Empty;

    [ObservableProperty]
    public partial MediaType MediaKind { get; set; } = MediaType.Image;

    public IReadOnlyList<MediaType> MediaKinds { get; } = [MediaType.Image, MediaType.Video];

    public override Task LoadAsync() => RunAsync(ReloadAsync);

    partial void OnSelectedSessionChanged(SessionRow? value) => _ = RunWhenFreeAsync(async () =>
    {
        Media.Clear();
        if (value is null)
        {
            return;
        }

        foreach (var m in await Services.History.ListMediaAsync(value.Session.Id, None).ConfigureAwait(true))
        {
            Media.Add(m);
        }
    });

    partial void OnReplaySpeedChanged(double value)
    {
        if (_replay is not null)
        {
            _replay.Speed = value;
        }
    }

    [RelayCommand]
    private Task RefreshListAsync() => RunAsync(ReloadAsync);

    [RelayCommand]
    private Task ExportCsvAsync() => ExportAsync(FlightExportFormat.Csv);

    [RelayCommand]
    private Task ExportNativeAsync() => ExportAsync(FlightExportFormat.Native);

    [RelayCommand]
    private Task VerifyAsync() => RunAsync(async () =>
    {
        if (_lastExport is null)
        {
            Message = "Export a session first.";
            return;
        }

        var result = await Services.Export.VerifyAsync(_lastExport, None).ConfigureAwait(true);
        Message = result.Outcome switch
        {
            ExportVerificationOutcome.Verified => $"{_lastExport}: checksum matches. The file is unchanged.",
            ExportVerificationOutcome.Mismatch => $"{_lastExport}: checksum does NOT match. The file has changed since it was exported.",
            _ => $"{_lastExport}: {result.Outcome}.",
        };
    });

    [RelayCommand]
    private Task PlayAsync() => RunAsync(async () =>
    {
        if (SelectedSession is not { } row)
        {
            return;
        }

        await StopReplayAsync().ConfigureAwait(true);
        _replay = await Services.Replay.OpenAsync(row.Session.Id, None).ConfigureAwait(true);
        _replay.Speed = ReplaySpeed;
        _replayStop = new CancellationTokenSource();
        var replay = _replay;
        var stop = _replayStop.Token;

        // The replay runs off the UI thread; the page reads its position on each tick.
        _ = Task.Run(() => replay.RunAsync(stop), CancellationToken.None);
        _ = Task.Run(
            async () =>
            {
                await foreach (var _ in replay.Frames.ReadAllAsync(CancellationToken.None).ConfigureAwait(false))
                {
                    // Frames are consumed so the queue never fills; the page shows position and counts.
                }
            },
            CancellationToken.None);
        Message = "Replaying recorded data. Nothing is sent to any vehicle.";
    });

    [RelayCommand]
    private void Pause() => _replay?.Pause();

    [RelayCommand]
    private void Resume() => _replay?.Resume();

    [RelayCommand]
    private Task StopAsync() => StopReplayAsync();

    [RelayCommand]
    private Task AttachMediaAsync() => RunAsync(async () =>
    {
        if (SelectedSession is not { } row)
        {
            return;
        }

        var result = await Services.History.AttachMediaAsync(row.Session.Id, MediaKind, MediaPath, None).ConfigureAwait(true);
        Message = result.Succeeded ? "Media attached." : result.Error;
        if (result.Succeeded)
        {
            Media.Add(result.Media!);
            MediaPath = string.Empty;
        }
    });

    public void Refresh()
    {
        if (_replay is { } r)
        {
            ReplayText = string.Create(CultureInfo.CurrentCulture, $"{r.State} at {r.Speed:0.#}x · {r.Published} of {r.Session.RecordCount} samples · recorded time {Display.LocalTime(r.Position)}");
        }
    }

    public void Dispose()
    {
        _replayStop?.Cancel();
        _replayStop?.Dispose();
        _replayStop = null;
        if (_replay is { } replay)
        {
            _ = replay.DisposeAsync().AsTask();
            _replay = null;
        }
    }

    private Task ExportAsync(FlightExportFormat format) => RunAsync(async () =>
    {
        if (SelectedSession is not { } row)
        {
            return;
        }

        var result = await Services.Export.ExportAsync(row.Session.Id, format, None).ConfigureAwait(true);
        _lastExport = result.FileName;
        Message = $"Exported {result.RecordCount} samples to Flights\\Exports\\{result.FileName}, with a SHA-256 checksum file next to it.";
    });

    private async Task StopReplayAsync()
    {
        if (_replay is not null)
        {
            Dispose();
            ReplayText = "Replay stopped";
        }

        await Task.CompletedTask.ConfigureAwait(true);
    }

    private async Task ReloadAsync()
    {
        var selected = SelectedSession?.Session.Id;
        Sessions.Clear();
        foreach (var s in await Services.History.SearchAsync(new FlightSessionQuery(), PageRequest.First(200), None).ConfigureAwait(true))
        {
            Sessions.Add(new SessionRow(s));
        }

        SelectedSession = Sessions.FirstOrDefault(s => s.Session.Id == selected) ?? Sessions.FirstOrDefault();
    }
}

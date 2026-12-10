using System.Collections.ObjectModel;
using System.Globalization;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using TrigunAeroOS.Application.Abstractions.Persistence;
using TrigunAeroOS.Application.Abstractions.Telemetry;
using TrigunAeroOS.Application.FlightLogs;
using TrigunAeroOS.Application.Settings;
using TrigunAeroOS.Domain.FlightSessions;
using TrigunAeroOS.Domain.Vehicles;

namespace TrigunAeroOS.Desktop.ViewModels.Pages;

/// <summary>
/// Telemetry source and flight recording. Both only receive and store data: connecting opens a
/// receive-only link, and recording writes what arrives. Nothing here sends anything to a vehicle.
/// </summary>
public sealed partial class FlightOperationsViewModel(ShellViewModel shell) : PageViewModel(shell, shell.Logger), ILivePage
{
    public IReadOnlyList<string> Sources { get; } = ["Simulator: sample vehicle", "Simulator: fault injection", "Replay file (.tsim)"];

    public ObservableCollection<VehicleProfile> Vehicles { get; } = [];

    [ObservableProperty]
    public partial string SelectedSource { get; set; } = "Simulator: sample vehicle";

    [ObservableProperty]
    public partial string ReplayFileName { get; set; } = string.Empty;

    [ObservableProperty]
    public partial VehicleProfile? SelectedVehicle { get; set; }

    [ObservableProperty]
    public partial string ConnectionText { get; set; } = string.Empty;

    [ObservableProperty]
    public partial string CountersText { get; set; } = string.Empty;

    [ObservableProperty]
    public partial string RecorderText { get; set; } = string.Empty;

    [ObservableProperty]
    public partial bool IsRecording { get; set; }

    public bool IsReplay => SelectedSource.StartsWith("Replay", StringComparison.Ordinal);

    partial void OnSelectedSourceChanged(string value) => OnPropertyChanged(nameof(IsReplay));

    public override Task LoadAsync() => RunAsync(async () =>
    {
        Vehicles.Clear();
        foreach (var v in await Services.Vehicles.ListAsync(PageRequest.First(), None).ConfigureAwait(true))
        {
            Vehicles.Add(v);
        }

        SelectedVehicle ??= Vehicles.FirstOrDefault();
        Refresh();
    });

    [RelayCommand]
    private Task ConnectAsync() => RunAsync(async () =>
    {
        var profile = SelectedSource switch
        {
            "Simulator: fault injection" => new TransportProfile(TransportKind.Simulator, SimulatorScenarios.FaultInjection),
            "Replay file (.tsim)" => new TransportProfile(TransportKind.Replay, ReplayFileName: ReplayFileName.Trim()),
            _ => new TransportProfile(TransportKind.Simulator, SimulatorScenarios.SampleVehicle),
        };
        var state = await Services.Telemetry.ConnectAsync(profile, None).ConfigureAwait(true);
        Message = "Connection: " + state;
    });

    [RelayCommand]
    private Task DisconnectAsync() => RunAsync(async () =>
    {
        await Services.Telemetry.DisconnectAsync(None).ConfigureAwait(true);
        Message = "Disconnected.";
    });

    [RelayCommand]
    private Task StartRecordingAsync() => RunAsync(async () =>
    {
        if (SelectedVehicle is not { } vehicle)
        {
            Message = "Choose the vehicle this recording belongs to. Add one under Fleet if the list is empty.";
            return;
        }

        var source = SelectedSource.StartsWith("Replay", StringComparison.Ordinal) ? FlightSessionSource.Replay : FlightSessionSource.Simulator;
        await Services.Recorder.StartAsync(vehicle.Id, source, None).ConfigureAwait(true);
        Message = "Recording started.";
    });

    [RelayCommand]
    private Task StopRecordingAsync() => RunAsync(async () =>
    {
        var status = await Services.Recorder.StopAsync(None).ConfigureAwait(true);
        Message = status.RecordsDropped > 0
            ? $"Recording stopped: {status.RecordsWritten} samples saved, {status.RecordsDropped} could not be kept (the session is marked as having gaps)."
            : $"Recording stopped: {status.RecordsWritten} samples saved.";
    });

    public void Refresh()
    {
        var c = Services.Telemetry.Diagnostics.Read();
        ConnectionText = "State: " + Services.Telemetry.State;
        CountersText = string.Create(CultureInfo.CurrentCulture, $"Samples {c.Samples} · invalid fields {c.InvalidFields} · sequence gaps {c.SequenceGaps} · stale times {c.StaleTimestamps} · timeouts {c.ReadTimeouts} · reconnects {c.Reconnects} · dropped {c.SubscriberDrops + c.BufferOverflows}");
        var r = Services.Recorder.Status;
        IsRecording = r.State == RecorderState.Recording;
        RecorderText = r.State switch
        {
            RecorderState.Recording => string.Create(CultureInfo.CurrentCulture, $"Recording: {r.RecordsWritten} saved, {r.RecordsDropped} dropped, {r.Batches} checkpoints"),
            RecorderState.Failed => "The last recording stopped: " + (r.LastError ?? "a write failed"),
            RecorderState.Stopping => "Stopping…",
            _ => "Not recording",
        };
    }
}

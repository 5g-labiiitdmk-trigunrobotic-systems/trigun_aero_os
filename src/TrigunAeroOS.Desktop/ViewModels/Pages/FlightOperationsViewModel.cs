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
/// A real drone is reached over a serial/USB telemetry radio or UDP with MAVLink 2, read-only
/// (ADR-0017).
/// </summary>
public sealed partial class FlightOperationsViewModel(ShellViewModel shell) : PageViewModel(shell, shell.Logger), ILivePage
{
    public const string SampleSimulator = "Simulator: sample vehicle";
    public const string FaultSimulator = "Simulator: fault injection";
    public const string ControllableSimulator = "Simulator: controllable vehicle";
    public const string ReplaySource = "Replay file (.tsim)";
    public const string SerialSource = "Serial / USB telemetry radio (MAVLink)";
    public const string UdpSource = "UDP network (MAVLink)";

    public IReadOnlyList<string> Sources { get; } = [SampleSimulator, ControllableSimulator, FaultSimulator, ReplaySource, SerialSource, UdpSource];

    public ObservableCollection<string> SerialPorts { get; } = [];

    public IReadOnlyList<int> BaudRates { get; } = TelemetrySettings.SupportedBaudRates;

    [ObservableProperty]
    public partial string? SelectedSerialPort { get; set; }

    /// <summary>57,600 is the usual rate for SiK telemetry radios; USB cables to a flight controller often use 115,200.</summary>
    [ObservableProperty]
    public partial int SelectedBaudRate { get; set; } = 57_600;

    [ObservableProperty]
    public partial string UdpPort { get; set; } = TelemetrySettings.DefaultUdpPort.ToString(CultureInfo.InvariantCulture);

    public ObservableCollection<VehicleProfile> Vehicles { get; } = [];

    [ObservableProperty]
    public partial string SelectedSource { get; set; } = SampleSimulator;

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

    public bool IsReplay => SelectedSource == ReplaySource;

    public bool IsSerial => SelectedSource == SerialSource;

    public bool IsUdp => SelectedSource == UdpSource;

    /// <summary>A short hint for the chosen source.</summary>
    public string SourceHint => SelectedSource switch
    {
        ControllableSimulator => "Fly it from Mission Control with the flight buttons or an Xbox-compatible gamepad.",
        SerialSource => "Receive-only. ArduPilot sends position and battery only after its stream rates (SRn_ or MAVn_ parameters) are set once in its setup tool. See the user guide.",
        UdpSource => "Receive-only. Point the drone, companion computer or SITL at this PC on this port. Windows may ask to allow the app through the firewall.",
        _ => string.Empty,
    };

    public bool HasSourceHint => SourceHint.Length > 0;

    partial void OnSelectedSourceChanged(string value)
    {
        OnPropertyChanged(nameof(HasSourceHint));
        OnPropertyChanged(nameof(IsReplay));
        OnPropertyChanged(nameof(IsSerial));
        OnPropertyChanged(nameof(IsUdp));
        OnPropertyChanged(nameof(SourceHint));
        if (value == SerialSource && SerialPorts.Count == 0)
        {
            RefreshPorts();
        }
    }

    /// <summary>Lists the serial ports Windows knows about now (a radio plugged in later needs a refresh).</summary>
    [RelayCommand]
    private void RefreshPorts()
    {
        var previous = SelectedSerialPort;
        SerialPorts.Clear();
        foreach (var port in Services.TelemetrySources.SerialPorts())
        {
            SerialPorts.Add(port);
        }

        SelectedSerialPort = SerialPorts.Contains(previous ?? string.Empty) ? previous : SerialPorts.FirstOrDefault();
        Message = SerialPorts.Count == 0
            ? "No serial ports found. Plug in the telemetry radio or USB cable, wait for Windows to install its driver, then refresh."
            : string.Create(CultureInfo.CurrentCulture, $"{SerialPorts.Count} serial port(s) found.");
    }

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
        TransportProfile profile;
        switch (SelectedSource)
        {
            case FaultSimulator:
                profile = new TransportProfile(TransportKind.Simulator, SimulatorScenarios.FaultInjection);
                break;
            case ControllableSimulator:
                profile = new TransportProfile(TransportKind.Simulator, SimulatorScenarios.Controllable);
                break;
            case ReplaySource:
                profile = new TransportProfile(TransportKind.Replay, ReplayFileName: ReplayFileName.Trim());
                break;
            case SerialSource:
                if (string.IsNullOrEmpty(SelectedSerialPort))
                {
                    Message = "Choose the serial port of the telemetry radio or USB cable. Use Refresh if it is not listed.";
                    return;
                }

                profile = new TransportProfile(TransportKind.Serial, SerialPort: SelectedSerialPort, BaudRate: SelectedBaudRate);
                break;
            case UdpSource:
                if (!int.TryParse(UdpPort.Trim(), NumberStyles.None, CultureInfo.InvariantCulture, out var port))
                {
                    Message = "Enter the UDP port as a number, for example 14550.";
                    return;
                }

                profile = new TransportProfile(TransportKind.Udp, UdpPort: port);
                break;
            default:
                profile = new TransportProfile(TransportKind.Simulator, SimulatorScenarios.SampleVehicle);
                break;
        }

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

        var source = Services.Telemetry.CurrentProfile?.Kind switch
        {
            TransportKind.Replay => FlightSessionSource.Replay,
            TransportKind.Serial or TransportKind.Udp => FlightSessionSource.Live,
            _ => FlightSessionSource.Simulator,
        };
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
        ConnectionText = Services.Telemetry.LastError is { Length: > 0 } error
            ? "State: " + Services.Telemetry.State + " · " + error
            : "State: " + Services.Telemetry.State;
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

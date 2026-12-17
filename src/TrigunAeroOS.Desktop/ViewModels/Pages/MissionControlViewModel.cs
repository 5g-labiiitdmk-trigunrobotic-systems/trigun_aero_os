using System.Collections.ObjectModel;
using System.Globalization;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using TrigunAeroOS.Application.Abstractions.Persistence;
using TrigunAeroOS.Application.Abstractions.Simulation;
using TrigunAeroOS.Application.Abstractions.Telemetry;
using TrigunAeroOS.Desktop.Presentation;
using TrigunAeroOS.Domain.Geofences;
using TrigunAeroOS.Domain.Missions;

namespace TrigunAeroOS.Desktop.ViewModels.Pages;

/// <summary>
/// A flight-control button from the design. It acts on the built-in simulator only (ADR-0017):
/// the command goes to <see cref="TrigunAeroOS.Application.Simulation.SimulatorControlService"/>,
/// which has no path to a real vehicle.
/// </summary>
public sealed record ControlAction(string Title, string Icon, SimulatorCommand Command, string GamepadButton)
{
    public string Hint => $"{Title} the simulated vehicle (gamepad: {GamepadButton}). {MissionControlViewModel.ControlsNotice}";
}

/// <summary>
/// Mission Control from the owner's design of 2026-12-15: a full-size map with the mission,
/// fence, track and vehicle; a right-hand column with the flight display, telemetry, video and
/// messages; and the flight-control strip. The strip flies the built-in controllable simulator
/// (owner's choice "Buttons plus a gamepad", 2026-12-17). Real vehicles stay receive-only until
/// the flight-command safety specification is approved, so with any other link the buttons are
/// disabled.
/// </summary>
public sealed partial class MissionControlViewModel : PageViewModel, ILivePage
{
    public const string ControlsNotice = "These controls fly the built-in simulator only. Real vehicles are receive-only until the flight-command safety specification is approved.";

    /// <summary>The strip's header while the controllable simulator is not the live link.</summary>
    public const string ControlsShortNotice = "Simulator only · connect \"Simulator: controllable vehicle\" on Flight Operations";

    /// <summary>The breadcrumb and strip title when nothing identifies a vehicle.</summary>
    public const string NoVehicle = "No vehicle";

    private Mission? _mission;
    private IReadOnlyList<Geofence> _geofences = [];

    public MissionControlViewModel(ShellViewModel shell)
        : base(shell, shell.Logger)
    {
        Live = shell.Live;
    }

    public LiveStatusViewModel Live { get; }

    public ObservableCollection<MissionSummary> Missions { get; } = [];

    [ObservableProperty]
    public partial MissionSummary? SelectedMission { get; set; }

    [ObservableProperty]
    public partial MapScene Scene { get; set; } = MapScene.Empty;

    [ObservableProperty]
    public partial string MissionName { get; set; } = "No mission selected";

    [ObservableProperty]
    public partial string MissionStatus { get; set; } = Display.Missing;

    [ObservableProperty]
    public partial string WaypointCount { get; set; } = Display.Missing;

    [ObservableProperty]
    public partial string RouteLength { get; set; } = Display.Missing;

    [ObservableProperty]
    public partial string PlannedAltitude { get; set; } = Display.Missing;

    [ObservableProperty]
    public partial string ZoneCount { get; set; } = Display.Missing;

    /// <summary>Good when the mission passed its checks, caution otherwise.</summary>
    [ObservableProperty]
    public partial Tone MissionTone { get; set; } = Tone.Neutral;

    [ObservableProperty]
    public partial string MissionTag { get; set; } = Display.Missing;

    /// <summary>The mission's vehicle, for the breadcrumb and the flight-control header.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(FlightControlTitle))]
    public partial string VehicleName { get; set; } = NoVehicle;

    /// <summary>The selected mission's vehicle, when it names one.</summary>
    private string? _missionVehicleName;

    /// <summary>True while the controllable simulator is the live link: the strip's buttons work.</summary>
    [ObservableProperty]
    [NotifyCanExecuteChangedFor(nameof(RunSimulatorControlCommand))]
    public partial bool ControlsAvailable { get; set; }

    /// <summary>The strip header's right-hand text: simulator state, or why the buttons are off.</summary>
    [ObservableProperty]
    public partial string ControlStatusText { get; set; } = ControlsShortNotice;

    /// <summary>True when there are no missions to choose: the toolbar shows a hint instead of an empty list.</summary>
    [ObservableProperty]
    public partial bool HasNoMissions { get; set; }

    public string FlightControlTitle => "FLIGHT CONTROL · " + VehicleName.ToUpperInvariant();

    /// <summary>True while no telemetry link is open: the map shows the "No vehicle connected" card.</summary>
    [ObservableProperty]
    public partial bool ShowNoVehicle { get; set; } = true;

    /// <summary>Keep the vehicle in the middle of the map.</summary>
    [ObservableProperty]
    public partial bool FollowVehicle { get; set; }

    /// <summary>Video in the large area and the map in the side panel.</summary>
    [ObservableProperty]
    public partial bool IsVideoSwapped { get; set; }

    public bool HasMessages => Live.Messages.Count > 0;

    /// <summary>The strip's buttons left of the gap; ABORT stands apart on the right.</summary>
    public IReadOnlyList<ControlAction> ControlActions { get; } =
    [
        new("Arm", "Power", SimulatorCommand.Arm, "Start"),
        new("Takeoff", "Takeoff", SimulatorCommand.Takeoff, "A"),
        new("Land", "Land", SimulatorCommand.Land, "B"),
        new("RTL", "Home", SimulatorCommand.ReturnToLaunch, "Y"),
        new("Pause", "Pause", SimulatorCommand.Pause, "X"),
    ];

    /// <summary>ABORT stops and holds the simulated vehicle where it is (the safety specification's recommended Abort; motors are never cut).</summary>
    public ControlAction AbortAction { get; } = new("Abort", "Abort", SimulatorCommand.Abort, "LB + RB");

    /// <summary>A strip button: acts on the controllable simulator only.</summary>
    [RelayCommand(CanExecute = nameof(ControlsAvailable))]
    private Task RunSimulatorControlAsync(ControlAction? action) => RunAsync(async () =>
    {
        if (action is null)
        {
            return;
        }

        var result = await Services.SimulatorControl.ExecuteAsync(action.Command, None).ConfigureAwait(true);
        Message = result.Message;
        Refresh();
    });

    [RelayCommand]
    private void ToggleFollow() => FollowVehicle = !FollowVehicle;

    [RelayCommand]
    private void SwapVideo() => IsVideoSwapped = !IsVideoSwapped;

    /// <summary>Clears the flight path drawn on the map. Recorded flights are not affected.</summary>
    [RelayCommand]
    private void ClearTrail()
    {
        Live.ClearTrack();
        Refresh();
        Message = "Flight path cleared from the map. Recorded flights are not affected.";
    }

    /// <summary>The "No vehicle connected" card's button: telemetry links are opened on Flight Operations.</summary>
    [RelayCommand]
    private Task OpenConnectionAsync() => Shell.NavigateAsync(Section.FlightOperations);

    /// <summary>The empty video panel's button: the test pattern is opened on Live Feed.</summary>
    [RelayCommand]
    private Task OpenLiveFeedAsync() => Shell.NavigateAsync(Section.LiveFeed);

    public override Task LoadAsync() => RunAsync(async () =>
    {
        Missions.Clear();
        foreach (var m in await Services.Missions.ListAsync(includeArchived: false, PageRequest.First(), None).ConfigureAwait(true))
        {
            Missions.Add(m);
        }

        SelectedMission ??= Missions.FirstOrDefault();
        HasNoMissions = Missions.Count == 0;
        Refresh();
    });

    partial void OnSelectedMissionChanged(MissionSummary? value) => _ = RunWhenFreeAsync(async () =>
    {
        if (value is null)
        {
            _mission = null;
            _geofences = [];
            _missionVehicleName = null;
            Refresh();
            return;
        }

        _mission = await Services.Missions.GetAsync(value.Id, None).ConfigureAwait(true);
        _geofences = await Services.Geofences.ListAsync(value.Id, None).ConfigureAwait(true);
        var readiness = await Services.Missions.GetReadinessAsync(value.Id, None).ConfigureAwait(true);
        MissionName = value.Name;
        MissionStatus = readiness.IsReady ? "Validated" : "Not ready: " + readiness.Reason;
        MissionTone = readiness.IsReady ? Tone.Good : Tone.Warning;
        MissionTag = readiness.IsReady ? "Ready" : "Not ready";
        _missionVehicleName = value.VehicleId is { } vehicleId && await Services.Vehicles.GetAsync(vehicleId, None).ConfigureAwait(true) is { } vehicle
            ? vehicle.Name
            : null;
        if (_mission is not null)
        {
            WaypointCount = _mission.Waypoints.Count.ToString(System.Globalization.CultureInfo.CurrentCulture);
            RouteLength = Display.Number(MissionFacts.RouteLengthMeters(_mission.Waypoints) / 1000, "km", 2);
            PlannedAltitude = MissionFacts.HighestAltitude(_mission.Waypoints);
        }

        ZoneCount = _geofences.Count.ToString(System.Globalization.CultureInfo.CurrentCulture);
        Refresh();
    });

    public void Refresh()
    {
        ShowNoVehicle = Live.Link.Value == "Not connected";
        VehicleName = CurrentVehicleName();
        RefreshControls();
        OnPropertyChanged(nameof(HasMessages));
        (double, double)? vehicle = Live.Latitude is { } lat && Live.Longitude is { } lon ? (lat, lon) : null;
        Scene = MissionFacts.Scene(_mission, _geofences, Live.Track, vehicle, Live.HeadingDegrees) with { Home = Live.Home };
    }

    /// <summary>
    /// The mission's vehicle when it names one; otherwise whatever is connected (for example
    /// "MAVLink system 1" or the simulator), so a live link never reads "No vehicle".
    /// </summary>
    private string CurrentVehicleName()
    {
        if (_missionVehicleName is { } name)
        {
            return name;
        }

        if (ShowNoVehicle)
        {
            return NoVehicle;
        }

        var telemetry = Services.Telemetry;
        return telemetry.CurrentProfile?.Kind switch
        {
            TransportKind.Simulator when Services.SimulatorControl.IsAvailable => "Simulator (controllable)",
            TransportKind.Simulator => "Simulator",
            TransportKind.Replay => "Replay",
            _ => telemetry.CurrentSourceId is { Length: > 0 } source ? source : "Connected vehicle",
        };
    }

    private void RefreshControls()
    {
        ControlsAvailable = Services.SimulatorControl.IsAvailable;
        if (!ControlsAvailable)
        {
            ControlStatusText = ControlsShortNotice;
            return;
        }

        var status = Services.SimulatorControl.Status;
        var gamepad = Services.Gamepad.IsConnected ? "gamepad connected" : "no gamepad";
        ControlStatusText = string.Create(CultureInfo.CurrentCulture, $"Simulator · {ModeText(status.Mode)} · {status.AltitudeMeters:0.0} m · {gamepad}");
    }

    private static string ModeText(SimulatedFlightMode mode) => mode switch
    {
        SimulatedFlightMode.Disarmed => "Disarmed",
        SimulatedFlightMode.ArmedOnGround => "Armed",
        SimulatedFlightMode.TakingOff => "Taking off",
        SimulatedFlightMode.Hold => "Holding",
        SimulatedFlightMode.Manual => "Gamepad",
        SimulatedFlightMode.ReturningHome => "Returning home",
        SimulatedFlightMode.Landing => "Landing",
        _ => mode.ToString(),
    };
}

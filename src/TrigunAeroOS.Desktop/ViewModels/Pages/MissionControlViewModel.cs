using System.Collections.ObjectModel;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using TrigunAeroOS.Application.Abstractions.Persistence;
using TrigunAeroOS.Desktop.Presentation;
using TrigunAeroOS.Domain.Geofences;
using TrigunAeroOS.Domain.Missions;

namespace TrigunAeroOS.Desktop.ViewModels.Pages;

/// <summary>A flight-control button from the design. Every one is disabled until a safety specification is approved.</summary>
public sealed record ControlAction(string Title, string Icon);

/// <summary>
/// Mission Control from the owner's design of 2026-12-15: a full-size map with the mission,
/// fence, track and vehicle; a right-hand column with the flight display, telemetry, video and
/// messages; and the flight-control strip. The strip's buttons are shown but disabled: the owner
/// chose to make them work, which first needs an approved safety specification and a chosen
/// autopilot protocol (decision of 2026-12-10).
/// </summary>
public sealed partial class MissionControlViewModel : PageViewModel, ILivePage
{
    public const string ControlsNotice = "Flight controls are not available yet. They need an approved safety specification and a chosen autopilot protocol. Nothing on this screen sends commands to a vehicle.";

    /// <summary>The short form shown in the flight-control strip's header.</summary>
    public const string ControlsShortNotice = "Unavailable · needs an approved safety specification";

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
    public partial string VehicleName { get; set; } = "No vehicle";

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
        new("Arm", "Power"),
        new("Takeoff", "Takeoff"),
        new("Land", "Land"),
        new("RTL", "Home"),
        new("Pause", "Pause"),
    ];

    [RelayCommand]
    private void ToggleFollow() => FollowVehicle = !FollowVehicle;

    [RelayCommand]
    private void SwapVideo() => IsVideoSwapped = !IsVideoSwapped;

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
    });

    partial void OnSelectedMissionChanged(MissionSummary? value) => _ = RunWhenFreeAsync(async () =>
    {
        if (value is null)
        {
            _mission = null;
            _geofences = [];
            return;
        }

        _mission = await Services.Missions.GetAsync(value.Id, None).ConfigureAwait(true);
        _geofences = await Services.Geofences.ListAsync(value.Id, None).ConfigureAwait(true);
        var readiness = await Services.Missions.GetReadinessAsync(value.Id, None).ConfigureAwait(true);
        MissionName = value.Name;
        MissionStatus = readiness.IsReady ? "Validated" : "Not ready: " + readiness.Reason;
        MissionTone = readiness.IsReady ? Tone.Good : Tone.Warning;
        MissionTag = readiness.IsReady ? "Ready" : "Not ready";
        VehicleName = value.VehicleId is { } vehicleId && await Services.Vehicles.GetAsync(vehicleId, None).ConfigureAwait(true) is { } vehicle
            ? vehicle.Name
            : "No vehicle";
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
        OnPropertyChanged(nameof(HasMessages));
        (double, double)? vehicle = Live.Latitude is { } lat && Live.Longitude is { } lon ? (lat, lon) : null;
        Scene = MissionFacts.Scene(_mission, _geofences, Live.Track, vehicle, Live.HeadingDegrees) with { Home = Live.Home };
    }
}

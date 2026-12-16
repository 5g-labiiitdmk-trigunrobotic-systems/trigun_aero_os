using System.Collections.ObjectModel;
using CommunityToolkit.Mvvm.ComponentModel;
using TrigunAeroOS.Application.Abstractions.Persistence;
using TrigunAeroOS.Desktop.Presentation;
using TrigunAeroOS.Domain.Geofences;
using TrigunAeroOS.Domain.Missions;

namespace TrigunAeroOS.Desktop.ViewModels.Pages;

/// <summary>A flight-control button from the mockup. Every one is disabled until a safety specification is approved.</summary>
public sealed record ControlAction(string Title, string Glyph, string Tone);

/// <summary>
/// The Mission Control dashboard from the owner's mockup: map, vehicle card, live feed, system
/// status, mission bar, telemetry and the altitude history. Flight-control buttons are shown but
/// disabled: the owner chose to make them work, which first needs an approved safety
/// specification and a chosen autopilot protocol (decision of 2026-12-10).
/// </summary>
public sealed partial class MissionControlViewModel : PageViewModel, ILivePage
{
    public const string ControlsNotice = "Flight controls are not available yet. They need an approved safety specification and a chosen autopilot protocol. Nothing on this screen sends commands to a vehicle.";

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

    /// <summary>The vehicle reports no mission progress in the test protocol, so none is invented.</summary>
    public string Progress { get; } = "Not reported by the vehicle";

    public string FlightMode { get; } = "Not reported by the vehicle";

    public string Environment { get; } = "No weather source is connected. Wind, temperature and humidity are not shown until one is chosen.";

    public string ControlsText { get; } = ControlsNotice;

    public IReadOnlyList<ControlAction> QuickActions { get; } =
    [
        new("Takeoff", "", "Good"),
        new("Land", "", "Info"),
        new("Pause", "", "Warning"),
        new("Abort", "", "Bad"),
        new("RTL", "", "Accent"),
        new("Arm / Disarm", "", "Info"),
    ];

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
        (double, double)? vehicle = Live.Latitude is { } lat && Live.Longitude is { } lon ? (lat, lon) : null;
        Scene = MissionFacts.Scene(_mission, _geofences, Live.Track, vehicle, Live.HeadingDegrees);
    }
}

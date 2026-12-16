using System.Collections.ObjectModel;
using System.Globalization;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using TrigunAeroOS.Application.Abstractions.Persistence;
using TrigunAeroOS.Desktop.Presentation;
using TrigunAeroOS.Domain.Common;
using TrigunAeroOS.Domain.Missions;
using TrigunAeroOS.Domain.Missions.Validation;
using TrigunAeroOS.Domain.Vehicles;

namespace TrigunAeroOS.Desktop.ViewModels.Pages;

/// <summary>One editable waypoint row. Text, so a half-typed number is not lost; parsed on save.</summary>
public sealed partial class WaypointRow : ObservableObject
{
    [ObservableProperty]
    public partial int Number { get; set; }

    [ObservableProperty]
    public partial string Latitude { get; set; } = string.Empty;

    [ObservableProperty]
    public partial string Longitude { get; set; } = string.Empty;

    [ObservableProperty]
    public partial string Altitude { get; set; } = string.Empty;

    [ObservableProperty]
    public partial AltitudeReference Reference { get; set; } = AltitudeReference.RelativeToHome;

    [ObservableProperty]
    public partial string Speed { get; set; } = string.Empty;

    public static WaypointRow From(Waypoint w, int number) => new()
    {
        Number = number,
        Latitude = w.Coordinate.Latitude.ToString("R", CultureInfo.CurrentCulture),
        Longitude = w.Coordinate.Longitude.ToString("R", CultureInfo.CurrentCulture),
        Altitude = w.AltitudeMeters?.ToString("R", CultureInfo.CurrentCulture) ?? string.Empty,
        Reference = w.AltitudeReference == AltitudeReference.None ? AltitudeReference.RelativeToHome : w.AltitudeReference,
        Speed = w.SpeedMetersPerSecond?.ToString("R", CultureInfo.CurrentCulture) ?? string.Empty,
    };

    /// <summary>Builds the waypoint, or explains in plain words what is wrong with this row.</summary>
    public Waypoint ToWaypoint()
    {
        if (!Input.TryNumber(Latitude, out var lat) || !Input.TryNumber(Longitude, out var lon))
        {
            throw new DomainValidationException($"Waypoint {Number}: latitude and longitude must be numbers.");
        }

        if (!Input.TryOptionalNumber(Altitude, out var alt) || !Input.TryOptionalNumber(Speed, out var speed))
        {
            throw new DomainValidationException($"Waypoint {Number}: altitude and speed must be numbers or left empty.");
        }

        return new Waypoint(new GeoCoordinate(lat, lon), alt, alt is null ? AltitudeReference.None : Reference, speed);
    }
}

/// <summary>Mission list, waypoint editing, validation with every issue listed, and mission file import/export.</summary>
public sealed partial class MissionPlannerViewModel(ShellViewModel shell) : PageViewModel(shell, shell.Logger)
{
    private const long MaxMissionFileBytes = 10L * 1024 * 1024;

    public ObservableCollection<MissionSummary> Missions { get; } = [];

    public ObservableCollection<VehicleProfile> Vehicles { get; } = [];

    public ObservableCollection<WaypointRow> Waypoints { get; } = [];

    public ObservableCollection<ValidationIssue> Issues { get; } = [];

    /// <summary>The check results as the design shows them: one line per issue, worst first.</summary>
    public ObservableCollection<CheckLine> CheckLines { get; } = [];

    public IReadOnlyList<AltitudeReference> References { get; } = [AltitudeReference.RelativeToHome, AltitudeReference.AboveMeanSeaLevel, AltitudeReference.AboveTerrain];

    public IFileDialogs Dialogs { get; init; } = new WindowsFileDialogs();

    [ObservableProperty]
    public partial MissionSummary? SelectedMission { get; set; }

    [ObservableProperty]
    public partial VehicleProfile? SelectedVehicle { get; set; }

    [ObservableProperty]
    public partial WaypointRow? SelectedWaypoint { get; set; }

    [ObservableProperty]
    public partial string NewMissionName { get; set; } = string.Empty;

    [ObservableProperty]
    public partial string Readiness { get; set; } = Display.Missing;

    [ObservableProperty]
    public partial MapScene Scene { get; set; } = MapScene.Empty;

    /// <summary>"Ready" or "Not ready", for the tag beside the checks.</summary>
    [ObservableProperty]
    public partial string ReadinessTag { get; set; } = Display.Missing;

    [ObservableProperty]
    public partial Tone ReadinessTone { get; set; } = Tone.Neutral;

    /// <summary>Planned waypoint altitudes in order, for the altitude profile under the map.</summary>
    [ObservableProperty]
    public partial IReadOnlyList<double> PlannedAltitudes { get; set; } = [];

    [ObservableProperty]
    public partial string ProfileSummary { get; set; } = string.Empty;

    public int ErrorCount => Issues.Count(i => i.Severity == IssueSeverity.Error);

    public int WarningCount => Issues.Count(i => i.Severity == IssueSeverity.Warning);

    public bool HasIssues => Issues.Count > 0;

    public override Task LoadAsync() => RunAsync(ReloadAsync);

    partial void OnSelectedMissionChanged(MissionSummary? value) => _ = RunWhenFreeAsync(LoadMissionAsync);

    [RelayCommand]
    private Task CreateAsync() => RunAsync(async () =>
    {
        var id = await Services.Missions.CreateAsync(NewMissionName, SelectedVehicle?.Id, None).ConfigureAwait(true);
        NewMissionName = string.Empty;
        await ReloadAsync().ConfigureAwait(true);
        SelectedMission = Missions.FirstOrDefault(m => m.Id == id);
        Message = "Mission created. Add waypoints, then save and validate.";
    });

    [RelayCommand]
    private void AddWaypoint()
    {
        var last = Waypoints.LastOrDefault();
        var row = last is null ? new WaypointRow() : new WaypointRow { Latitude = last.Latitude, Longitude = last.Longitude, Altitude = last.Altitude, Reference = last.Reference, Speed = last.Speed };
        row.Number = Waypoints.Count + 1;
        Waypoints.Add(row);
        SelectedWaypoint = row;
        UpdateProfile();
    }

    [RelayCommand]
    private void RemoveWaypoint()
    {
        if (SelectedWaypoint is { } row)
        {
            Waypoints.Remove(row);
            for (var i = 0; i < Waypoints.Count; i++)
            {
                Waypoints[i].Number = i + 1;
            }

            UpdateProfile();
        }
    }

    [RelayCommand]
    private Task SaveAsync() => RunAsync(async () =>
    {
        if (SelectedMission is not { } mission)
        {
            Message = "Choose or create a mission first.";
            return;
        }

        var waypoints = Waypoints.Select(r => r.ToWaypoint()).ToList();
        await Services.Missions.SetWaypointsAsync(mission.Id, waypoints, None).ConfigureAwait(true);
        if (SelectedVehicle?.Id != mission.VehicleId)
        {
            await Services.Missions.AssignVehicleAsync(mission.Id, SelectedVehicle?.Id, None).ConfigureAwait(true);
        }

        await LoadMissionAsync().ConfigureAwait(true);
        Message = "Saved. Press Check again before flying: any change withdraws readiness.";
    });

    [RelayCommand]
    private Task ValidateAsync() => RunAsync(async () =>
    {
        if (SelectedMission is not { } mission)
        {
            return;
        }

        var result = await Services.Missions.ValidateAsync(mission.Id, None).ConfigureAwait(true);
        Issues.Clear();
        foreach (var issue in result.Issues.OrderByDescending(i => i.Severity).ThenBy(i => i.WaypointIndex))
        {
            Issues.Add(issue);
        }

        RaiseCheckCounts();
        Message = result.IsValid
            ? $"Validation passed with {result.Warnings.Count} warning(s)."
            : $"Validation found {result.Errors.Count} error(s) and {result.Warnings.Count} warning(s).";
        await UpdateReadinessAsync(mission.Id).ConfigureAwait(true);
    });

    [RelayCommand]
    private Task ArchiveAsync() => RunAsync(async () =>
    {
        if (SelectedMission is { } mission)
        {
            await Services.Missions.ArchiveAsync(mission.Id, None).ConfigureAwait(true);
            await ReloadAsync().ConfigureAwait(true);
            Message = "Mission archived.";
        }
    });

    [RelayCommand]
    private Task ImportAsync() => RunAsync(async () =>
    {
        var text = await Dialogs.OpenTextAsync("Import mission", "Trigun mission (*.trigun-mission.json)|*.trigun-mission.json|JSON files (*.json)|*.json", MaxMissionFileBytes).ConfigureAwait(true);
        if (text is null)
        {
            return;
        }

        var result = await Services.Missions.ImportAsync(text, None).ConfigureAwait(true);
        if (!result.Succeeded)
        {
            Message = "The file was not imported:\n" + string.Join("\n", result.Errors);
            return;
        }

        await ReloadAsync().ConfigureAwait(true);
        SelectedMission = Missions.FirstOrDefault(m => m.Id == result.MissionId);
        Message = "Mission imported as a draft. Choose its vehicle and validate it.";
    });

    [RelayCommand]
    private Task ExportAsync() => RunAsync(async () =>
    {
        if (SelectedMission is not { } mission)
        {
            return;
        }

        var json = await Services.Missions.ExportAsync(mission.Id, None).ConfigureAwait(true);
        if (await Dialogs.SaveTextAsync("Export mission", "Trigun mission (*.trigun-mission.json)|*.trigun-mission.json", mission.Name + ".trigun-mission.json", json).ConfigureAwait(true))
        {
            Message = "Mission exported.";
        }
    });

    private async Task ReloadAsync()
    {
        var selected = SelectedMission?.Id;
        Missions.Clear();
        foreach (var m in await Services.Missions.ListAsync(includeArchived: false, PageRequest.First(), None).ConfigureAwait(true))
        {
            Missions.Add(m);
        }

        Vehicles.Clear();
        foreach (var v in await Services.Vehicles.ListAsync(PageRequest.First(), None).ConfigureAwait(true))
        {
            Vehicles.Add(v);
        }

        SelectedMission = Missions.FirstOrDefault(m => m.Id == selected) ?? Missions.FirstOrDefault();
    }

    private async Task LoadMissionAsync()
    {
        Waypoints.Clear();
        Issues.Clear();
        RaiseCheckCounts();
        UpdateProfile();
        if (SelectedMission is not { } summary)
        {
            Readiness = Display.Missing;
            ReadinessTag = Display.Missing;
            ReadinessTone = Tone.Neutral;
            Scene = MapScene.Empty;
            return;
        }

        var mission = await Services.Missions.GetAsync(summary.Id, None).ConfigureAwait(true);
        if (mission is null)
        {
            return;
        }

        for (var i = 0; i < mission.Waypoints.Count; i++)
        {
            Waypoints.Add(WaypointRow.From(mission.Waypoints[i], i + 1));
        }

        UpdateProfile();
        SelectedVehicle = Vehicles.FirstOrDefault(v => v.Id == mission.VehicleId);
        var zones = await Services.Geofences.ListAsync(mission.Id, None).ConfigureAwait(true);
        Scene = MissionFacts.Scene(mission, zones, [], null, null);
        await UpdateReadinessAsync(mission.Id).ConfigureAwait(true);
    }

    private async Task UpdateReadinessAsync(Guid missionId)
    {
        var readiness = await Services.Missions.GetReadinessAsync(missionId, None).ConfigureAwait(true);
        Readiness = readiness.IsReady ? "Ready: the latest validation passed and nothing has changed since." : "Not ready: " + readiness.Reason;
        ReadinessTag = readiness.IsReady ? "Ready" : "Not ready";
        ReadinessTone = readiness.IsReady ? Tone.Good : Tone.Warning;
    }

    private void RaiseCheckCounts()
    {
        CheckLines.Clear();
        foreach (var issue in Issues)
        {
            CheckLines.Add(CheckLine.From(issue));
        }

        OnPropertyChanged(nameof(ErrorCount));
        OnPropertyChanged(nameof(WarningCount));
        OnPropertyChanged(nameof(HasIssues));
    }

    /// <summary>Altitudes as typed (rows that do not parse are left out) and the route summary.</summary>
    private void UpdateProfile()
    {
        var altitudes = new List<double>();
        foreach (var row in Waypoints)
        {
            if (double.TryParse(row.Altitude, System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out var a)
                || double.TryParse(row.Altitude, System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.CurrentCulture, out a))
            {
                altitudes.Add(a);
            }
        }

        PlannedAltitudes = altitudes;
        ProfileSummary = altitudes.Count == 0
            ? "No waypoints"
            : $"{Waypoints.Count} waypoints · max {altitudes.Max():0} m";
    }
}

/// <summary>One line of the planner's check panel.</summary>
public sealed record CheckLine(Tone Tone, string Icon, string Word, string Where, string Message)
{
    public static CheckLine From(ValidationIssue issue)
    {
        ArgumentNullException.ThrowIfNull(issue);
        var where = issue.WaypointIndex is int index
            ? "WP " + (index + 1).ToString(CultureInfo.InvariantCulture)
            : string.Empty;
        return issue.Severity == IssueSeverity.Error
            ? new CheckLine(Tone.Bad, "Fail", "FAIL", where, issue.Message)
            : new CheckLine(Tone.Warning, "Warning", "WARN", where, issue.Message);
    }
}

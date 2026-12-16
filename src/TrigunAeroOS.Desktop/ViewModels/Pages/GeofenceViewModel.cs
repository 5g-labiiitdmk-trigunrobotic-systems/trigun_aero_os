using System.Collections.ObjectModel;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using TrigunAeroOS.Application.Abstractions.Persistence;
using TrigunAeroOS.Application.Missions;
using TrigunAeroOS.Desktop.Presentation;
using TrigunAeroOS.Domain.Common;
using TrigunAeroOS.Domain.Geofences;

namespace TrigunAeroOS.Desktop.ViewModels.Pages;

/// <summary>
/// Mission geofences. Corners are typed as "latitude, longitude", one per line; the ring is closed
/// automatically. Shapes are checked by the geofence service, which explains every refusal.
/// </summary>
public sealed partial class GeofenceViewModel(ShellViewModel shell) : PageViewModel(shell, shell.Logger)
{
    public ObservableCollection<Application.Abstractions.Persistence.MissionSummary> Missions { get; } = [];

    public ObservableCollection<Geofence> Geofences { get; } = [];

    public IReadOnlyList<GeofenceZoneType> ZoneTypes { get; } = [GeofenceZoneType.Inclusion, GeofenceZoneType.Exclusion];

    public string Disclaimer { get; } = "Geofences here are planning checks only. They are not a substitute for geofencing on the aircraft or for airspace authorisation.";

    [ObservableProperty]
    public partial Application.Abstractions.Persistence.MissionSummary? SelectedMission { get; set; }

    [ObservableProperty]
    public partial Geofence? SelectedGeofence { get; set; }

    [ObservableProperty]
    public partial string Name { get; set; } = string.Empty;

    [ObservableProperty]
    public partial GeofenceZoneType ZoneType { get; set; } = GeofenceZoneType.Exclusion;

    [ObservableProperty]
    public partial string Corners { get; set; } = string.Empty;

    [ObservableProperty]
    public partial MapScene Scene { get; set; } = MapScene.Empty;

    public override Task LoadAsync() => RunAsync(async () =>
    {
        Missions.Clear();
        foreach (var m in await Services.Missions.ListAsync(includeArchived: false, PageRequest.First(), None).ConfigureAwait(true))
        {
            Missions.Add(m);
        }

        SelectedMission ??= Missions.FirstOrDefault();
    });

    partial void OnSelectedMissionChanged(Application.Abstractions.Persistence.MissionSummary? value) => _ = RunWhenFreeAsync(ReloadAsync);

    partial void OnSelectedGeofenceChanged(Geofence? value)
    {
        if (value is null)
        {
            return;
        }

        Name = value.Name;
        ZoneType = value.ZoneType;
        Corners = string.Join(Environment.NewLine, value.Exterior.Take(value.Exterior.Count - 1).Select(c => FormattableString.Invariant($"{c.Latitude}, {c.Longitude}")));
    }

    [RelayCommand]
    private Task CreateAsync() => RunAsync(async () =>
    {
        if (SelectedMission is not { } mission)
        {
            Message = "Choose a mission first.";
            return;
        }

        Show(await Services.Geofences.CreateAsync(mission.Id, BuildInput(), None).ConfigureAwait(true), "Geofence saved.");
        await ReloadAsync().ConfigureAwait(true);
    });

    [RelayCommand]
    private Task UpdateAsync() => RunAsync(async () =>
    {
        if (SelectedGeofence is not { } fence)
        {
            Message = "Choose a geofence to change.";
            return;
        }

        Show(await Services.Geofences.UpdateAsync(fence.Id, BuildInput(), None).ConfigureAwait(true), "Geofence updated. The mission needs validating again.");
        await ReloadAsync().ConfigureAwait(true);
    });

    [RelayCommand]
    private Task DeleteAsync() => RunAsync(async () =>
    {
        if (SelectedGeofence is { } fence)
        {
            await Services.Geofences.DeleteAsync(fence.Id, None).ConfigureAwait(true);
            await ReloadAsync().ConfigureAwait(true);
            Message = "Geofence deleted. The mission needs validating again.";
        }
    });

    /// <summary>Parses "lat, lon" lines into a closed ring. Exposed for tests.</summary>
    public static IReadOnlyList<GeoCoordinate> ParseCorners(string text)
    {
        var points = new List<GeoCoordinate>();
        var lines = (text ?? string.Empty).Split(['\r', '\n'], StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
        for (var i = 0; i < lines.Length; i++)
        {
            var parts = lines[i].Split([',', ';', ' ', '\t'], StringSplitOptions.RemoveEmptyEntries);
            if (parts.Length != 2 || !Input.TryNumber(parts[0], out var lat) || !Input.TryNumber(parts[1], out var lon))
            {
                throw new DomainValidationException($"Line {i + 1}: write each corner as \"latitude, longitude\", for example 28.6139, 77.2090.");
            }

            points.Add(new GeoCoordinate(lat, lon));
        }

        if (points.Count > 0 && points[0] != points[^1])
        {
            points.Add(points[0]);
        }

        return points;
    }

    private GeofenceInput BuildInput() => new(Name, ZoneType, ParseCorners(Corners), [], null);

    private void Show(GeofenceSaveResult result, string success) =>
        Message = result.Succeeded ? success : "Not saved:\n" + string.Join("\n", result.Errors);

    private async Task ReloadAsync()
    {
        Geofences.Clear();
        if (SelectedMission is not { } summary)
        {
            Scene = MapScene.Empty;
            return;
        }

        foreach (var g in await Services.Geofences.ListAsync(summary.Id, None).ConfigureAwait(true))
        {
            Geofences.Add(g);
        }

        var mission = await Services.Missions.GetAsync(summary.Id, None).ConfigureAwait(true);
        Scene = MissionFacts.Scene(mission, Geofences, [], null, null);
    }
}

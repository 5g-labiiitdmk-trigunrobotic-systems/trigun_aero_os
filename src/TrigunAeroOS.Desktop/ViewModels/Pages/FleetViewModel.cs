using System.Collections.ObjectModel;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using TrigunAeroOS.Application.Abstractions.Persistence;
using TrigunAeroOS.Desktop.Presentation;
using TrigunAeroOS.Domain.Common;
using TrigunAeroOS.Domain.Missions;
using TrigunAeroOS.Domain.Vehicles;

namespace TrigunAeroOS.Desktop.ViewModels.Pages;

/// <summary>
/// Vehicle profiles. Limits are optional and need the document they come from: the application
/// never invents a limit (blueprint 7.4).
/// </summary>
public sealed partial class FleetViewModel(ShellViewModel shell) : PageViewModel(shell, shell.Logger)
{
    public ObservableCollection<VehicleProfile> Vehicles { get; } = [];

    public IReadOnlyList<AltitudeReference> References { get; } = [AltitudeReference.RelativeToHome, AltitudeReference.AboveMeanSeaLevel, AltitudeReference.AboveTerrain];

    [ObservableProperty]
    public partial VehicleProfile? SelectedVehicle { get; set; }

    [ObservableProperty]
    public partial string Name { get; set; } = string.Empty;

    [ObservableProperty]
    public partial string VehicleType { get; set; } = "multirotor";

    [ObservableProperty]
    public partial string MaxAltitude { get; set; } = string.Empty;

    [ObservableProperty]
    public partial AltitudeReference MaxAltitudeReference { get; set; } = AltitudeReference.RelativeToHome;

    [ObservableProperty]
    public partial string MaxSpeed { get; set; } = string.Empty;

    [ObservableProperty]
    public partial string MaxWaypoints { get; set; } = string.Empty;

    [ObservableProperty]
    public partial string LimitsSource { get; set; } = string.Empty;

    [ObservableProperty]
    public partial string SelectedLimits { get; set; } = Display.Missing;

    /// <summary>Fleet summary strip: all profiles, and how many have documented limits.</summary>
    public int VehicleCount => Vehicles.Count;

    public int WithLimitsCount => Vehicles.Count(v => v.Limits.HasAnyLimit);

    public int WithoutLimitsCount => Vehicles.Count(v => !v.Limits.HasAnyLimit);

    public override Task LoadAsync() => RunAsync(ReloadAsync);

    partial void OnSelectedVehicleChanged(VehicleProfile? value)
    {
        if (value is null)
        {
            SelectedLimits = Display.Missing;
            return;
        }

        var l = value.Limits;
        SelectedLimits = l == VehicleLimits.None
            ? "No documented limits. Mission checks against limits are skipped, and validation says so."
            : $"Max altitude {Display.Number(l.MaxAltitudeMeters, "m", 0)} ({l.MaxAltitudeReference}), max speed {Display.Number(l.MaxSpeedMetersPerSecond, "m/s")}, max waypoints {l.MaxWaypoints?.ToString(System.Globalization.CultureInfo.CurrentCulture) ?? Display.Missing}. Source: {l.Source}";
    }

    [RelayCommand]
    private Task CreateAsync() => RunAsync(async () =>
    {
        await Services.Vehicles.CreateAsync(Name, VehicleType, null, BuildLimits(), None).ConfigureAwait(true);
        Name = string.Empty;
        await ReloadAsync().ConfigureAwait(true);
        Message = "Vehicle added.";
    });

    [RelayCommand]
    private Task SaveLimitsAsync() => RunAsync(async () =>
    {
        if (SelectedVehicle is not { } vehicle)
        {
            return;
        }

        await Services.Vehicles.SetLimitsAsync(vehicle.Id, BuildLimits() ?? VehicleLimits.None, None).ConfigureAwait(true);
        await ReloadAsync().ConfigureAwait(true);
        Message = "Limits saved. Missions for this vehicle need validating again.";
    });

    private VehicleLimits? BuildLimits()
    {
        if (!Input.TryOptionalNumber(MaxAltitude, out var altitude) || !Input.TryOptionalNumber(MaxSpeed, out var speed) || !Input.TryOptionalNumber(MaxWaypoints, out var count))
        {
            throw new DomainValidationException("Limits must be numbers or left empty.");
        }

        if (altitude is null && speed is null && count is null)
        {
            return null;
        }

        return new VehicleLimits(altitude, altitude is null ? AltitudeReference.None : MaxAltitudeReference, speed, count is null ? null : (int)count, altitude is null ? [] : [MaxAltitudeReference], LimitsSource);
    }

    private async Task ReloadAsync()
    {
        var selected = SelectedVehicle?.Id;
        Vehicles.Clear();
        foreach (var v in await Services.Vehicles.ListAsync(PageRequest.First(), None).ConfigureAwait(true))
        {
            Vehicles.Add(v);
        }

        SelectedVehicle = Vehicles.FirstOrDefault(v => v.Id == selected) ?? Vehicles.FirstOrDefault();
        OnPropertyChanged(nameof(VehicleCount));
        OnPropertyChanged(nameof(WithLimitsCount));
        OnPropertyChanged(nameof(WithoutLimitsCount));
    }
}

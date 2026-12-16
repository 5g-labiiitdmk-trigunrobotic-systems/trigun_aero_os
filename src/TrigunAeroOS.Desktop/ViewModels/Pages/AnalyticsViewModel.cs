using System.Collections.ObjectModel;
using System.Globalization;
using CommunityToolkit.Mvvm.ComponentModel;
using TrigunAeroOS.Application.Abstractions.Persistence;
using TrigunAeroOS.Desktop.Presentation;
using TrigunAeroOS.Domain.FlightSessions;

namespace TrigunAeroOS.Desktop.ViewModels.Pages;

/// <summary>Session summaries computed in the database, and the altitude profile and track of the first samples.</summary>
public sealed partial class AnalyticsViewModel(ShellViewModel shell) : PageViewModel(shell, shell.Logger)
{
    public ObservableCollection<SessionRow> Sessions { get; } = [];

    public ObservableCollection<StatusItem> Facts { get; } = [];

    [ObservableProperty]
    public partial SessionRow? SelectedSession { get; set; }

    [ObservableProperty]
    public partial IReadOnlyList<double> Altitudes { get; set; } = [];

    [ObservableProperty]
    public partial MapScene Scene { get; set; } = MapScene.Empty;

    [ObservableProperty]
    public partial string ProfileNote { get; set; } = string.Empty;

    [ObservableProperty]
    public partial IReadOnlyList<double> Speeds { get; set; } = [];

    [ObservableProperty]
    public partial IReadOnlyList<double> Voltages { get; set; } = [];

    /// <summary>Chart header summaries, such as "max 119.2".</summary>
    [ObservableProperty]
    public partial string AltitudeNote { get; set; } = string.Empty;

    [ObservableProperty]
    public partial string SpeedNote { get; set; } = string.Empty;

    [ObservableProperty]
    public partial string VoltageNote { get; set; } = string.Empty;

    /// <summary>The breadcrumb's last part: the selected flight's start time.</summary>
    public string SelectedTitle => SelectedSession?.Started ?? "No flight selected";

    public override Task LoadAsync() => RunAsync(async () =>
    {
        Sessions.Clear();
        foreach (var s in await Services.History.SearchAsync(new FlightSessionQuery(), PageRequest.First(200), None).ConfigureAwait(true))
        {
            Sessions.Add(new SessionRow(s));
        }

        SelectedSession ??= Sessions.FirstOrDefault();
    });

    partial void OnSelectedSessionChanged(SessionRow? value) => _ = RunWhenFreeAsync(async () =>
    {
        Facts.Clear();
        Altitudes = [];
        Speeds = [];
        Voltages = [];
        AltitudeNote = SpeedNote = VoltageNote = string.Empty;
        Scene = MapScene.Empty;
        OnPropertyChanged(nameof(SelectedTitle));
        if (value is null)
        {
            return;
        }

        var s = await Services.History.GetSummaryAsync(value.Session.Id, None).ConfigureAwait(true);
        void Add(string label, string text) => Facts.Add(new StatusItem(label, text, Tone.Neutral));
        Add("Samples", s.RecordCount.ToString(CultureInfo.CurrentCulture));
        Add("Duration", Display.Duration(s.Duration));
        Add("Samples with position", s.PositionCount.ToString(CultureInfo.CurrentCulture));
        Add("Highest altitude (relative)", Display.Number(s.MaxAltitudeRelativeMeters, "m", 0));
        Add("Highest altitude (sea level)", Display.Number(s.MaxAltitudeMslMeters, "m", 0));
        Add("Top ground speed", Display.Number(s.MaxGroundSpeedMetersPerSecond, "m/s"));
        Add("Lowest battery", Display.Number(s.MinBatteryRemainingPercent, "%", 0));
        Add("Samples with rejected values", s.RecordsWithRejectedFields.ToString(CultureInfo.CurrentCulture));
        Add("Samples dropped while recording", value.Session.DroppedRecordCount.ToString(CultureInfo.CurrentCulture));

        var records = await Services.History.ReadRecordsAsync(value.Session.Id, 0, Application.FlightLogs.FlightHistoryService.MaxRecordPage, None).ConfigureAwait(true);
        Altitudes = [.. records.Where(r => r.Sample.AltitudeRelativeMeters is not null).Select(r => r.Sample.AltitudeRelativeMeters!.Value)];
        Speeds = [.. records.Where(r => r.Sample.GroundSpeedMetersPerSecond is not null).Select(r => r.Sample.GroundSpeedMetersPerSecond!.Value)];
        Voltages = [.. records.Where(r => r.Sample.BatteryVoltage is not null).Select(r => r.Sample.BatteryVoltage!.Value)];
        AltitudeNote = Altitudes.Count == 0 ? "no data" : string.Create(CultureInfo.CurrentCulture, $"max {Altitudes.Max():0.0}");
        SpeedNote = Speeds.Count == 0 ? "no data" : string.Create(CultureInfo.CurrentCulture, $"max {Speeds.Max():0.0} · avg {Speeds.Average():0.0}");
        VoltageNote = Voltages.Count == 0 ? "no data" : string.Create(CultureInfo.CurrentCulture, $"{Voltages[0]:0.0} → {Voltages[^1]:0.0} · min {Voltages.Min():0.0}");
        Scene = new MapScene([], [], [.. records.Where(r => r.Sample.Latitude is not null && r.Sample.Longitude is not null).Select(r => (r.Sample.Latitude!.Value, r.Sample.Longitude!.Value))], null, null);
        ProfileNote = records.Count < s.RecordCount ? $"Showing the first {records.Count} of {s.RecordCount} samples." : string.Empty;
    });
}

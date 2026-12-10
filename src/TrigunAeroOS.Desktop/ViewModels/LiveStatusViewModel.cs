using System.Collections.ObjectModel;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using CommunityToolkit.Mvvm.ComponentModel;
using TrigunAeroOS.Application.Abstractions.Video;
using TrigunAeroOS.Application.Telemetry;
using TrigunAeroOS.Application.Video;
using TrigunAeroOS.Desktop.Presentation;
using TrigunAeroOS.Domain.Connections;
using TrigunAeroOS.Domain.Telemetry;

namespace TrigunAeroOS.Desktop.ViewModels;

/// <summary>
/// The live picture shared by the header, the status bar and the Mission Control page. Refreshed
/// on the UI thread from in-memory snapshots only (no database or disk access), so a refresh
/// never blocks the window.
/// </summary>
public sealed partial class LiveStatusViewModel(DesktopServices services) : ObservableObject
{
    private readonly TelemetryHistory _history = new();
    private (double Latitude, double Longitude)? _home;
    private ConnectionState _lastState = ConnectionState.Disconnected;

    [ObservableProperty]
    public partial StatusItem Link { get; set; } = LiveSummary.Link(ConnectionState.Disconnected);

    [ObservableProperty]
    public partial StatusItem Gps { get; set; } = new("GPS", "No data", Tone.Neutral);

    [ObservableProperty]
    public partial StatusItem Battery { get; set; } = new("Battery", "No data", Tone.Neutral);

    [ObservableProperty]
    public partial StatusItem Recording { get; set; } = new("Data recording", "Off", Tone.Neutral);

    [ObservableProperty]
    public partial StatusItem Camera { get; set; } = new("Camera", "Off", Tone.Neutral);

    [ObservableProperty]
    public partial Tone Overall { get; set; } = Tone.Good;

    [ObservableProperty]
    public partial string OverallText { get; set; } = "System healthy";

    public ObservableCollection<StatusItem> SystemStatus { get; } = [];

    [ObservableProperty]
    public partial double? AltitudeMeters { get; set; }

    [ObservableProperty]
    public partial double? SpeedMetersPerSecond { get; set; }

    [ObservableProperty]
    public partial double? BatteryPercent { get; set; }

    [ObservableProperty]
    public partial double? BatteryVolts { get; set; }

    [ObservableProperty]
    public partial double? Latitude { get; set; }

    [ObservableProperty]
    public partial double? Longitude { get; set; }

    [ObservableProperty]
    public partial double? HeadingDegrees { get; set; }

    [ObservableProperty]
    public partial double? RollDegrees { get; set; }

    [ObservableProperty]
    public partial double? PitchDegrees { get; set; }

    [ObservableProperty]
    public partial double? DistanceFromHomeMeters { get; set; }

    [ObservableProperty]
    public partial string VehicleState { get; set; } = "Not connected";

    [ObservableProperty]
    public partial IReadOnlyList<double> AltitudeHistory { get; set; } = [];

    [ObservableProperty]
    public partial IReadOnlyList<(double Latitude, double Longitude)> Track { get; set; } = [];

    [ObservableProperty]
    public partial ImageSource? VideoImage { get; set; }

    [ObservableProperty]
    public partial string VideoText { get; set; } = "No video source open";

    [ObservableProperty]
    public partial string StorageText { get; set; } = Display.Missing;

    public string AltitudeText => Display.Number(AltitudeMeters, "m", 0);

    public string SpeedText => Display.Number(SpeedMetersPerSecond, "m/s");

    public string BatteryText => BatteryPercent is null ? Display.Missing : Display.Number(BatteryPercent, "%", 0) + (BatteryVolts is null ? string.Empty : " (" + Display.Number(BatteryVolts, "V") + ")");

    public string LatitudeText => Display.Latitude(Latitude);

    public string LongitudeText => Display.Longitude(Longitude);

    public string DistanceText => DistanceFromHomeMeters is { } d && d >= 1000 ? Display.Number(d / 1000, "km") : Display.Number(DistanceFromHomeMeters, "m", 0);

    public string RollText => Display.Number(RollDegrees, "°");

    public string PitchText => Display.Number(PitchDegrees, "°");

    public string HeadingText => Display.Number(HeadingDegrees, "°");

    /// <summary>Called by the shell's timer. Cheap: reads in-memory state only.</summary>
    public void Refresh()
    {
        var state = services.Telemetry.State;
        if (state != _lastState && state == ConnectionState.Connecting)
        {
            // A new connection starts a new picture: no old track or home point carried over.
            _history.Clear();
            _home = null;
        }

        _lastState = state;
        var snapshot = services.Telemetry.Snapshot();
        Link = LiveSummary.Link(state);
        var position = snapshot[TelemetryField.Position];
        Gps = LiveSummary.Field("GPS", position, "Good");
        Battery = LiveSummary.Battery(snapshot[TelemetryField.BatteryRemaining]);
        Recording = LiveSummary.Recording(services.Recorder.Status);
        Camera = LiveSummary.Video(services.Video.Health);

        AltitudeMeters = Valid(snapshot, TelemetryField.AltitudeRelative);
        SpeedMetersPerSecond = Valid(snapshot, TelemetryField.GroundSpeed);
        BatteryPercent = Valid(snapshot, TelemetryField.BatteryRemaining);
        BatteryVolts = Valid(snapshot, TelemetryField.BatteryVoltage);
        HeadingDegrees = Valid(snapshot, TelemetryField.Heading);
        RollDegrees = Valid(snapshot, TelemetryField.Roll);
        PitchDegrees = Valid(snapshot, TelemetryField.Pitch);
        var at = position.Validity == TelemetryValidity.Valid ? position.Position : null;
        Latitude = at?.Latitude;
        Longitude = at?.Longitude;
        if (at is { } here)
        {
            _home ??= (here.Latitude, here.Longitude);
            DistanceFromHomeMeters = Display.DistanceMeters(_home.Value.Latitude, _home.Value.Longitude, here.Latitude, here.Longitude);
        }
        else
        {
            DistanceFromHomeMeters = null;
        }

        if (state is ConnectionState.Connected or ConnectionState.Degraded)
        {
            _history.Add(new HistoryPoint(services.Time.GetUtcNow(), at?.Latitude, at?.Longitude, AltitudeMeters));
        }

        AltitudeHistory = _history.Altitudes;
        Track = _history.Track;
        VehicleState = snapshot.Health switch
        {
            TelemetryHealth.Fresh => "Receiving telemetry",
            TelemetryHealth.Stale => "Telemetry stale",
            _ => state == ConnectionState.Disconnected ? "Not connected" : "Waiting for telemetry",
        };

        SystemStatus.Clear();
        foreach (var item in new[] { Link with { Label = "UAV communication" }, Gps, Battery, Camera, Recording })
        {
            SystemStatus.Add(item);
        }

        Overall = LiveSummary.Overall(SystemStatus);
        OverallText = Overall switch
        {
            Tone.Bad => "Needs attention",
            Tone.Warning => "Check status",
            _ => "System healthy",
        };

        RefreshVideo();
        OnPropertyChanged(string.Empty);
    }

    public void SetStorage(long? freeBytes) => StorageText = freeBytes is null ? Display.Missing : Display.Bytes(freeBytes) + " free";

    private static double? Valid(TelemetrySnapshot snapshot, TelemetryField field) =>
        snapshot[field] is { Validity: TelemetryValidity.Valid, Value: { } v } ? v : null;

    private void RefreshVideo()
    {
        var health = services.Video.Health;
        VideoFrame? latest = null;
        while (services.Video.Frames.TryRead(out var frame))
        {
            latest = frame; // only the newest frame is drawn; older ones are skipped, not queued
        }

        if (latest is not null)
        {
            VideoImage = ToBitmap(latest);
        }
        else if (health.State == VideoStreamState.Disconnected)
        {
            VideoImage = null;
        }

        VideoText = health.State switch
        {
            VideoStreamState.Streaming => $"{health.Provider} · {health.FramesPerSecond:0} fps · {health.FramesDropped} dropped · {health.DecodeErrors} bad frames",
            VideoStreamState.Stalled => "No frames for a while (stalled)",
            VideoStreamState.Connecting => "Connecting to the video source…",
            VideoStreamState.Faulted => "Video lost: " + (health.LastError ?? "the source stopped"),
            _ => "No video source open",
        };
    }

    private static BitmapSource? ToBitmap(VideoFrame frame)
    {
        if (frame.PixelFormat != "Gray8" || frame.Width <= 0 || frame.Height <= 0 || frame.Data.Length < frame.Width * frame.Height)
        {
            return null;
        }

        var bitmap = BitmapSource.Create(frame.Width, frame.Height, 96, 96, PixelFormats.Gray8, null, frame.Data.ToArray(), frame.Width);
        bitmap.Freeze();
        return bitmap;
    }
}

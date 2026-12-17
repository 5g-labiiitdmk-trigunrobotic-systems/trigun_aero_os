using System.Globalization;
using System.IO;
using System.Text;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using Microsoft.Data.Sqlite;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using TrigunAeroOS.Application.Abstractions.Simulation;
using TrigunAeroOS.Application.Simulation;
using TrigunAeroOS.Desktop.Composition;
using TrigunAeroOS.Desktop.ViewModels;
using TrigunAeroOS.Desktop.ViewModels.Pages;
using TrigunAeroOS.Desktop.Views;

namespace TrigunAeroOS.Desktop.Tests;

/// <summary>
/// Records a demo of the real application for the owner (request of 2026-12-17): the window is
/// driven through connecting a drone, flying the controllable simulator with the flight buttons
/// and gamepad-style stick input, and looking at the recorded flight. A JPEG of the window is
/// saved several times a second with a caption, plus a list of frame times; a separate CI job
/// turns them into an MP4. Runs only when TRIGUN_DEMO_DIR is set, so normal test runs skip it.
/// </summary>
public sealed class DemoRecordingTests : IDisposable
{
    private static readonly TimeSpan FrameInterval = TimeSpan.FromMilliseconds(200);

    private readonly string _root = Directory.CreateTempSubdirectory("trigun-demo-").FullName;

    [Fact]
    public void Record_a_demo_of_the_app() => WpfThread.Run(async () =>
    {
        var directory = Environment.GetEnvironmentVariable("TRIGUN_DEMO_DIR");
        if (string.IsNullOrWhiteSpace(directory))
        {
            return;
        }

        Directory.CreateDirectory(directory);
        var settingsDirectory = WriteSettings();
        var host = HostFactory.Create(settingsDirectory, _root);
        await host.StartAsync();
        await AppStartup.RunAsync(host.Services);
        var window = host.Services.GetRequiredService<ShellWindow>();
        var shell = host.Services.GetRequiredService<ShellViewModel>();
        var simulator = host.Services.GetRequiredService<SimulatorControlService>();
        window.ShowActivated = false;
        window.Width = 1440;
        window.Height = 900;
        window.Show();
        await shell.InitializeAsync();
        await WpfThread.Settle();

        await using var recorder = new FrameRecorder(window, shell, directory);

        await recorder.HoldAsync(TimeSpan.FromSeconds(3), "Trigun AeroOS 0.10.0 · Mission Control · nothing connected yet");

        // Set-up: a vehicle and a mission.
        var fleet = await OpenAsync<FleetViewModel>(shell, Section.Fleet);
        fleet.Name = "Quad 1";
        await fleet.CreateCommand.ExecuteAsync(null);
        Assert.Single(fleet.Vehicles);
        await recorder.HoldAsync(TimeSpan.FromSeconds(2.5), "Fleet · add the vehicle and its documented limits");

        var planner = await OpenAsync<MissionPlannerViewModel>(shell, Section.MissionPlanner);
        planner.NewMissionName = "Area survey 1";
        await planner.CreateCommand.ExecuteAsync(null);
        await Settle(shell);
        foreach (var (lat, lon) in new[] { (10.0, 20.0), (10.0015, 19.9995), (10.0022, 20.0018), (10.0004, 20.0026), (9.9988, 20.0012) })
        {
            planner.AddWaypointCommand.Execute(null);
            var row = planner.Waypoints[^1];
            row.Latitude = lat.ToString(CultureInfo.InvariantCulture);
            row.Longitude = lon.ToString(CultureInfo.InvariantCulture);
            row.Altitude = "40";
            row.Speed = "8";
            await recorder.HoldAsync(TimeSpan.FromSeconds(0.6), "Mission Planner · add waypoints");
        }

        planner.SelectedVehicle = planner.Vehicles.FirstOrDefault();
        await planner.SaveCommand.ExecuteAsync(null);
        await planner.ValidateCommand.ExecuteAsync(null);
        Assert.NotNull(planner.SelectedVehicle);
        await recorder.HoldAsync(TimeSpan.FromSeconds(2.5), "Mission Planner · save and check against the vehicle's limits");

        // Connecting a real drone: the sources (shown, not connected: there is no drone on CI).
        var operations = await OpenAsync<FlightOperationsViewModel>(shell, Section.FlightOperations);
        operations.SelectedSource = FlightOperationsViewModel.SerialSource;
        await recorder.HoldAsync(TimeSpan.FromSeconds(3.5), "Real drone · USB/serial telemetry radio, MAVLink (ArduPilot, PX4) · receive-only");
        operations.SelectedSource = FlightOperationsViewModel.UdpSource;
        await recorder.HoldAsync(TimeSpan.FromSeconds(3), "Real drone · UDP (SITL, companion computer, network radio) · receive-only");

        // The controllable simulator.
        operations.SelectedSource = FlightOperationsViewModel.ControllableSimulator;
        await recorder.HoldAsync(TimeSpan.FromSeconds(2), "Simulator · controllable vehicle");
        await operations.ConnectCommand.ExecuteAsync(null);
        operations.SelectedVehicle ??= operations.Vehicles.FirstOrDefault();
        await operations.StartRecordingCommand.ExecuteAsync(null);
        Assert.Equal("Recording started.", operations.Message);
        await recorder.HoldAsync(TimeSpan.FromSeconds(2), "Connect and start recording");

        var control = await OpenAsync<MissionControlViewModel>(shell, Section.MissionControl);
        await recorder.HoldAsync(TimeSpan.FromSeconds(2), "Mission Control · the flight buttons are live for the simulator");
        await control.RunSimulatorControlCommand.ExecuteAsync(Action(control, "Arm"));
        await recorder.HoldAsync(TimeSpan.FromSeconds(2), "Arm");
        await control.RunSimulatorControlCommand.ExecuteAsync(Action(control, "Takeoff"));
        await recorder.UntilAsync(() => simulator.Status.Mode == SimulatedFlightMode.Hold, TimeSpan.FromSeconds(12), "Takeoff · climbs to 10 m and holds");
        await recorder.HoldAsync(TimeSpan.FromSeconds(1.5), "Holding at 10 m");

        // Gamepad-style stick input (the same path an Xbox controller uses).
        simulator.SetSticks(new StickInput(Forward: 1, Right: 0, Up: 0.4, YawRight: 0));
        await recorder.HoldAsync(TimeSpan.FromSeconds(9), "Gamepad · right stick forward, left stick up");
        simulator.SetSticks(new StickInput(Forward: 0.8, Right: 0, Up: 0, YawRight: 0.8));
        await recorder.HoldAsync(TimeSpan.FromSeconds(6), "Gamepad · turning right");
        simulator.SetSticks(new StickInput(Forward: 1, Right: 0.3, Up: 0, YawRight: 0));
        await recorder.HoldAsync(TimeSpan.FromSeconds(7), "Gamepad · forward");
        simulator.SetSticks(StickInput.Centred);
        await control.RunSimulatorControlCommand.ExecuteAsync(control.AbortAction);
        await recorder.HoldAsync(TimeSpan.FromSeconds(3), "ABORT · stops at once and holds (never cuts motors)");

        await control.RunSimulatorControlCommand.ExecuteAsync(Action(control, "RTL"));
        await recorder.UntilAsync(
            () => simulator.Status.Mode is SimulatedFlightMode.ArmedOnGround or SimulatedFlightMode.Disarmed,
            TimeSpan.FromSeconds(45),
            "RTL · climbs to 15 m, flies home, lands");
        await recorder.HoldAsync(TimeSpan.FromSeconds(2), "Landed at home");

        operations = await OpenAsync<FlightOperationsViewModel>(shell, Section.FlightOperations);
        await operations.StopRecordingCommand.ExecuteAsync(null);
        await operations.DisconnectCommand.ExecuteAsync(null);
        await recorder.HoldAsync(TimeSpan.FromSeconds(2), "Stop recording and disconnect");

        await OpenAsync(shell, Section.DataAndMedia);
        await recorder.HoldAsync(TimeSpan.FromSeconds(3), "Data & Media · the recorded flight, ready to export, verify and replay");
        await OpenAsync(shell, Section.Analytics);
        await recorder.HoldAsync(TimeSpan.FromSeconds(3), "Analytics · summary of the flight");
        await OpenAsync(shell, Section.MissionControl);
        await recorder.HoldAsync(TimeSpan.FromSeconds(2.5), "Real drones stay receive-only until the safety specification is approved");

        await recorder.DisposeAsync();
        window.Close();
        await AppShutdown.RunAsync(host, logger: null);
        host.Dispose();
    });

    public void Dispose()
    {
        SqliteConnection.ClearAllPools();
        try
        {
            Directory.Delete(_root, recursive: true);
        }
        catch (IOException)
        {
            // Log files may still be closing; the temp folder is cleaned up by the OS.
        }
    }

    private static ControlAction Action(MissionControlViewModel control, string title) => control.ControlActions.Single(a => a.Title == title);

    private static async Task<T> OpenAsync<T>(ShellViewModel shell, Section section)
        where T : PageViewModel
    {
        await OpenAsync(shell, section);
        return Assert.IsType<T>(shell.CurrentPage);
    }

    private static async Task OpenAsync(ShellViewModel shell, Section section)
    {
        await shell.NavigateAsync(section);
        await Settle(shell);
    }

    private static async Task Settle(ShellViewModel shell)
    {
        for (var i = 0; i < 20 && shell.CurrentPage?.IsBusy == true; i++)
        {
            await Task.Delay(50);
        }

        await WpfThread.Settle();
    }

    private string WriteSettings()
    {
        var settings = Path.Combine(_root, "settings");
        Directory.CreateDirectory(settings);
        var data = Path.Combine(_root, "data").Replace("\\", "\\\\", StringComparison.Ordinal);
        File.WriteAllText(Path.Combine(settings, "appsettings.json"), $$"""
            {
              "TrigunAeroOS": {
                "DataDirectory": "{{data}}",
                "DatabasePath": "Data/trigun-aeroos.db",
                "Security": { "SignInMode": "Automatic" },
                "Recording": { "FlushIntervalMilliseconds": 100 }
              }
            }
            """, new UTF8Encoding(false));
        return settings;
    }

    /// <summary>Saves captioned JPEG frames of the window and their times (frames.txt: file name and milliseconds).</summary>
    private sealed class FrameRecorder(Window window, ShellViewModel shell, string directory) : IAsyncDisposable
    {
        private readonly System.Diagnostics.Stopwatch _clock = System.Diagnostics.Stopwatch.StartNew();
        private readonly StringBuilder _index = new();
        private int _frame;
        private bool _written;

        public Task HoldAsync(TimeSpan duration, string caption) => UntilAsync(() => false, duration, caption);

        public async Task UntilAsync(Func<bool> done, TimeSpan limit, string caption)
        {
            var end = _clock.Elapsed + limit;
            var nextTick = TimeSpan.Zero;
            do
            {
                var started = _clock.Elapsed;
                if (started >= nextTick)
                {
                    await shell.TickAsync();
                    nextTick = started + TimeSpan.FromMilliseconds(250);
                }

                await Capture(caption);
                var wait = FrameInterval - (_clock.Elapsed - started);
                if (wait > TimeSpan.Zero)
                {
                    await Task.Delay(wait);
                }
            }
            while (!done() && _clock.Elapsed < end);
        }

        public async ValueTask DisposeAsync()
        {
            if (!_written)
            {
                _written = true;
                _index.Append(CultureInfo.InvariantCulture, $"end {_clock.ElapsedMilliseconds}\n");
                await File.WriteAllTextAsync(Path.Combine(directory, "frames.txt"), _index.ToString());
            }
        }

        private async Task Capture(string caption)
        {
            await WpfThread.Settle();
            var root = (FrameworkElement)window.Content;
            root.UpdateLayout();
            var size = new Rect(0, 0, root.ActualWidth, root.ActualHeight);
            var visual = new DrawingVisual();
            using (var dc = visual.RenderOpen())
            {
                dc.DrawRectangle(window.Background, null, size);
                dc.DrawRectangle(new VisualBrush(root), null, size);
                var text = new FormattedText(caption, CultureInfo.InvariantCulture, FlowDirection.LeftToRight, new Typeface("Segoe UI Semibold"), 20, Brushes.White, 1.0);
                var box = new Rect((size.Width - text.Width) / 2 - 18, size.Height - text.Height - 175, text.Width + 36, text.Height + 16);
                dc.DrawRoundedRectangle(new SolidColorBrush(Color.FromArgb(225, 10, 20, 30)), new Pen(new SolidColorBrush(Color.FromRgb(34, 211, 238)), 1.5), box, 8, 8);
                dc.DrawText(text, new Point(box.X + 18, box.Y + 8));
            }

            var bitmap = new RenderTargetBitmap((int)Math.Ceiling(size.Width), (int)Math.Ceiling(size.Height), 96, 96, PixelFormats.Pbgra32);
            bitmap.Render(visual);
            var encoder = new JpegBitmapEncoder { QualityLevel = 85 };
            encoder.Frames.Add(BitmapFrame.Create(bitmap));
            var name = string.Create(CultureInfo.InvariantCulture, $"frame_{_frame++:00000}.jpg");
            await using (var file = File.Create(Path.Combine(directory, name)))
            {
                encoder.Save(file);
            }

            _index.Append(CultureInfo.InvariantCulture, $"{name} {_clock.ElapsedMilliseconds}\n");
        }
    }
}

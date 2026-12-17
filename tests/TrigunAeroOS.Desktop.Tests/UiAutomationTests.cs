using System.Diagnostics;
using System.IO;
using System.Text;
using System.Windows;
using Microsoft.Data.Sqlite;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using TrigunAeroOS.Application.Abstractions.Files;
using TrigunAeroOS.Application.Abstractions.Persistence;
using TrigunAeroOS.Application.FlightLogs;
using TrigunAeroOS.Desktop.Composition;
using TrigunAeroOS.Desktop.Presentation;
using TrigunAeroOS.Desktop.Themes;
using TrigunAeroOS.Desktop.ViewModels;
using TrigunAeroOS.Desktop.ViewModels.Pages;
using TrigunAeroOS.Desktop.Views;
using TrigunAeroOS.Domain.FlightSessions;
using Xunit.Abstractions;

namespace TrigunAeroOS.Desktop.Tests;

/// <summary>
/// Phase 7 UI automation: the real application (real composition root, settings file, data
/// folder, database and window) is started the way users start it, then driven through every
/// menu entry with simulator telemetry and a recording, closed, and started again. Any binding
/// error WPF reports while doing so fails the test, which catches misspelt property names that
/// compile and load without complaint.
/// </summary>
public sealed class UiAutomationTests(ITestOutputHelper output) : IDisposable
{
    private readonly string _root = Directory.CreateTempSubdirectory("trigun-ui-").FullName;

    [Fact]
    public void The_application_opens_every_screen_records_simulator_data_and_closes_cleanly() => WpfThread.Run(async () =>
    {
        var bindingErrors = new BindingErrorListener();
        PresentationTraceSources.Refresh();
        PresentationTraceSources.DataBindingSource.Listeners.Add(bindingErrors);
        PresentationTraceSources.DataBindingSource.Switch.Level = SourceLevels.Error;
        try
        {
            var settingsDirectory = WriteSettings();
            Guid sessionId;

            // Start-up time, from building the host to a ready Mission Control (blueprint 12: under 5 s
            // on the reference PC). In a test process the runtime is already loaded, so this is a lower bound.
            var startClock = Stopwatch.StartNew();
            var host = HostFactory.Create(settingsDirectory, _root);
            await host.StartAsync();
            await AppStartup.RunAsync(host.Services);

            // A second copy over the same data folder is refused while this one runs.
            Assert.Throws<ApplicationAlreadyRunningException>(() => HostFactory.Create(settingsDirectory, _root));

            var window = host.Services.GetRequiredService<ShellWindow>();
            var shell = host.Services.GetRequiredService<ShellViewModel>();
            window.ShowActivated = false;
            window.Width = 1440;
            window.Height = 900;
            window.Show();
            await shell.InitializeAsync();
            await WpfThread.Settle();
            output.WriteLine($"Start-up to a ready Mission Control: {startClock.Elapsed.TotalMilliseconds:F0} ms");

            // No sign-in screen: the app opens on Mission Control as the local administrator.
            Assert.True(shell.IsSignedIn);
            Assert.IsType<MissionControlViewModel>(shell.CurrentPage);
            Assert.Contains("Administrator", shell.UserText, StringComparison.Ordinal);

            // Every menu entry opens its page without an error message.
            foreach (var item in shell.Navigation)
            {
                await OpenAsync(shell, item.Section);
                Assert.True(shell.CurrentPage?.Message is null, $"{item.Title}: {shell.CurrentPage?.Message}");
            }

            // Fleet: add a vehicle.
            var fleet = await OpenAsync<FleetViewModel>(shell, Section.Fleet);
            fleet.Name = "Quad 1";
            await fleet.CreateCommand.ExecuteAsync(null);
            Assert.Single(fleet.Vehicles);

            // Mission Planner: a mission with a route around the simulator's home point.
            var planner = await OpenAsync<MissionPlannerViewModel>(shell, Section.MissionPlanner);
            planner.NewMissionName = "Area survey 1";
            await planner.CreateCommand.ExecuteAsync(null);
            await Settle(shell);
            foreach (var (lat, lon) in new[] { (10.0, 20.0), (10.0015, 19.9995), (10.0022, 20.0018), (10.0004, 20.0026), (9.9988, 20.0012) })
            {
                planner.AddWaypointCommand.Execute(null);
                var row = planner.Waypoints[^1];
                row.Latitude = lat.ToString(System.Globalization.CultureInfo.InvariantCulture);
                row.Longitude = lon.ToString(System.Globalization.CultureInfo.InvariantCulture);
                row.Altitude = "60";
                row.Speed = "8";
            }

            planner.SelectedVehicle = planner.Vehicles.FirstOrDefault();
            await planner.SaveCommand.ExecuteAsync(null);
            await planner.ValidateCommand.ExecuteAsync(null);
            Assert.Equal(5, planner.Waypoints.Count);

            // Geofence: an inclusion zone around the route.
            var fences = await OpenAsync<GeofenceViewModel>(shell, Section.Geofence);
            fences.Name = "Survey boundary";
            fences.ZoneType = TrigunAeroOS.Domain.Geofences.GeofenceZoneType.Inclusion;
            fences.Corners = "9.9975, 19.9980\n10.0035, 19.9980\n10.0035, 20.0040\n9.9975, 20.0040";
            await fences.CreateCommand.ExecuteAsync(null);
            Assert.Single(fences.Geofences);

            // Flight Operations: connect the simulator and record.
            var operations = await OpenAsync<FlightOperationsViewModel>(shell, Section.FlightOperations);
            await operations.ConnectCommand.ExecuteAsync(null);
            Assert.Equal("Connection: Connected", operations.Message);
            await operations.StartRecordingCommand.ExecuteAsync(null);
            Assert.Equal("Recording started.", operations.Message);

            // Mission Control shows live values once the shell has ticked.
            await OpenAsync(shell, Section.MissionControl);
            for (var i = 0; i < 6; i++)
            {
                await Task.Delay(250);
                await shell.TickAsync();
            }

            await WpfThread.Settle();
            Assert.Equal(Tone.Good, shell.Live.Link.Tone);
            Assert.NotEqual(Display.Missing, shell.Live.AltitudeText);
            Assert.NotEqual(Display.Missing, shell.Live.LatitudeText);
            Assert.NotEmpty(shell.Live.AltitudeHistory);
            Assert.Equal("Active", shell.Live.Recording.Value);
            await CaptureAsync(window, "01-mission-control");

            // Live Feed with the test pattern, while the simulator is still flying.
            var feed = await OpenAsync<LiveFeedViewModel>(shell, Section.LiveFeed);
            await feed.ConnectCommand.ExecuteAsync(null);
            for (var i = 0; i < 4; i++)
            {
                await Task.Delay(250);
                await shell.TickAsync();
            }

            await CaptureAsync(window, "04-live-feed");
            await OpenAsync(shell, Section.FlightOperations);
            await shell.TickAsync();
            await CaptureAsync(window, "03-flight-operations");
            await feed.DisconnectCommand.ExecuteAsync(null);

            operations = await OpenAsync<FlightOperationsViewModel>(shell, Section.FlightOperations);
            await operations.StopRecordingCommand.ExecuteAsync(null);
            Assert.StartsWith("Recording stopped", operations.Message, StringComparison.Ordinal);
            await operations.DisconnectCommand.ExecuteAsync(null);

            // Data & Media and Analytics show the flight just recorded, selected on opening.
            var data = await OpenAsync<DataMediaViewModel>(shell, Section.DataAndMedia);
            Assert.Single(data.Sessions);
            sessionId = data.Sessions[0].Session.Id;
            await data.ExportCsvCommand.ExecuteAsync(null);
            await data.VerifyCommand.ExecuteAsync(null);
            Assert.Contains("checksum matches", data.Message, StringComparison.Ordinal);

            var analytics = await OpenAsync<AnalyticsViewModel>(shell, Section.Analytics);
            Assert.NotNull(analytics.SelectedSession);
            Assert.NotEmpty(analytics.Facts);
            Assert.NotEmpty(analytics.Altitudes);

            // The remaining screens, with the data created above.
            foreach (var (section, name) in new[]
            {
                (Section.MissionPlanner, "02-mission-planner"),
                (Section.Fleet, "05-fleet"),
                (Section.DataAndMedia, "06-data-and-media"),
                (Section.Analytics, "07-analytics"),
                (Section.Geofence, "08-geofence"),
                (Section.SystemSettings, "09-system-settings"),
            })
            {
                await OpenAsync(shell, section);
                await CaptureAsync(window, name);
            }

            // The light theme (ADR-0014), switched the way System Settings does, on every screen.
            Assert.True(shell.SetTheme(ThemeChoice.Light));
            Assert.True(ThemeManager.IsLight);
            foreach (var item in shell.Navigation)
            {
                await OpenAsync(shell, item.Section);
                Assert.True(shell.CurrentPage?.Message is null, $"{item.Title} (light): {shell.CurrentPage?.Message}");
                await CaptureAsync(window, $"{10 + shell.Navigation.ToList().IndexOf(item):00}-light-{item.Section.ToString().ToLowerInvariant()}");
            }

            Assert.True(shell.SetTheme(ThemeChoice.Dark));

            // ADR-0017: the serial/USB radio option, then the strip's buttons flying the controllable simulator.
            operations = await OpenAsync<FlightOperationsViewModel>(shell, Section.FlightOperations);
            operations.SelectedSource = FlightOperationsViewModel.SerialSource;
            Assert.True(operations.IsSerial);
            await WpfThread.Settle();
            await CaptureAsync(window, "19-connect-telemetry-radio");

            operations.SelectedSource = FlightOperationsViewModel.ControllableSimulator;
            await operations.ConnectCommand.ExecuteAsync(null);
            Assert.Equal("Connection: Connected", operations.Message);
            var control = await OpenAsync<MissionControlViewModel>(shell, Section.MissionControl);
            await shell.TickAsync();
            Assert.True(control.ControlsAvailable);
            Assert.NotEqual(MissionControlViewModel.NoVehicle, control.VehicleName);
            await control.RunSimulatorControlCommand.ExecuteAsync(control.ControlActions.Single(a => a.Title == "Arm"));
            await control.RunSimulatorControlCommand.ExecuteAsync(control.ControlActions.Single(a => a.Title == "Takeoff"));
            for (var i = 0; i < 12; i++)
            {
                await Task.Delay(250);
                await shell.TickAsync();
                await shell.PollGamepadAsync(); // no controller on CI: must do nothing and not fail
            }

            Assert.StartsWith("Simulator ·", control.ControlStatusText, StringComparison.Ordinal);

            // "Clear path" empties the trail on the map; the flight keeps drawing a new one.
            Assert.NotEmpty(shell.Live.Track);
            control.ClearTrailCommand.Execute(null);
            Assert.Empty(shell.Live.Track);
            Assert.Empty(control.Scene.Track);
            await WpfThread.Settle();
            await CaptureAsync(window, "20-flight-controls-simulator");
            await control.RunSimulatorControlCommand.ExecuteAsync(control.AbortAction);
            Assert.Contains("Holding", control.ControlStatusText, StringComparison.Ordinal);

            operations = await OpenAsync<FlightOperationsViewModel>(shell, Section.FlightOperations);
            await operations.DisconnectCommand.ExecuteAsync(null);
            control = await OpenAsync<MissionControlViewModel>(shell, Section.MissionControl);
            await shell.TickAsync();
            Assert.False(control.ControlsAvailable);
            Assert.False(control.RunSimulatorControlCommand.CanExecute(control.AbortAction));

            // Close as a user does, then shut down the way the application does at exit.
            window.Close();
            await AppShutdown.RunAsync(host, logger: null);

            // Start again: nothing was left open, and the recording is Completed, not recovered.
            var again = HostFactory.Create(settingsDirectory, _root);
            await again.StartAsync();
            await AppStartup.RunAsync(again.Services);
            await using (var uow = await again.Services.GetRequiredService<IUnitOfWorkFactory>().BeginAsync(CancellationToken.None))
            {
                var session = await uow.FlightSessions.GetByIdAsync(sessionId, CancellationToken.None);
                Assert.Equal(FlightSessionStatus.Completed, session!.Status);
                Assert.Empty(await uow.Sessions.ListOpenAsync(null, CancellationToken.None));
            }

            await AppShutdown.RunAsync(again, logger: null);
            Assert.True(bindingErrors.Errors.Count == 0, "Binding errors:\n" + string.Join("\n", bindingErrors.Errors));
        }
        finally
        {
            PresentationTraceSources.DataBindingSource.Listeners.Remove(bindingErrors);
            bindingErrors.Dispose();
        }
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

    private static async Task<T> OpenAsync<T>(ShellViewModel shell, Section section)
        where T : PageViewModel
    {
        await OpenAsync(shell, section);
        return Assert.IsType<T>(shell.CurrentPage);
    }

    private static async Task OpenAsync(ShellViewModel shell, Section section)
    {
        await shell.NavigateAsync(section);

        // Selection-driven loading runs after the page's own load; let it and the layout finish.
        for (var i = 0; i < 20 && shell.CurrentPage?.IsBusy == true; i++)
        {
            await Task.Delay(50);
        }

        await WpfThread.Settle();
    }

    private static async Task Settle(ShellViewModel shell)
    {
        for (var i = 0; i < 20 && shell.CurrentPage?.IsBusy == true; i++)
        {
            await Task.Delay(50);
        }

        await WpfThread.Settle();
    }

    /// <summary>
    /// Saves a PNG of the window when TRIGUN_SCREENSHOT_DIR is set (CI sets it), so the screens
    /// can be reviewed without a Windows PC.
    /// </summary>
    private static async Task CaptureAsync(Window window, string name)
    {
        var directory = Environment.GetEnvironmentVariable("TRIGUN_SCREENSHOT_DIR");
        if (string.IsNullOrWhiteSpace(directory))
        {
            return;
        }

        await WpfThread.Settle();
        var root = (FrameworkElement)window.Content;
        root.UpdateLayout();
        var size = new Rect(0, 0, root.ActualWidth, root.ActualHeight);
        var visual = new System.Windows.Media.DrawingVisual();
        using (var dc = visual.RenderOpen())
        {
            dc.DrawRectangle(window.Background, null, size);
            dc.DrawRectangle(new System.Windows.Media.VisualBrush(root), null, size);
        }

        const double Scale = 1.5;
        var bitmap = new System.Windows.Media.Imaging.RenderTargetBitmap(
            (int)Math.Ceiling(size.Width * Scale), (int)Math.Ceiling(size.Height * Scale), 96 * Scale, 96 * Scale, System.Windows.Media.PixelFormats.Pbgra32);
        bitmap.Render(visual);
        var encoder = new System.Windows.Media.Imaging.PngBitmapEncoder();
        encoder.Frames.Add(System.Windows.Media.Imaging.BitmapFrame.Create(bitmap));
        Directory.CreateDirectory(directory);
        await using var file = File.Create(Path.Combine(directory, name + ".png"));
        encoder.Save(file);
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

    private sealed class BindingErrorListener : TraceListener
    {
        private readonly StringBuilder _line = new();

        public List<string> Errors { get; } = [];

        public override void Write(string? message) => _line.Append(message);

        public override void WriteLine(string? message)
        {
            _line.Append(message);
            Errors.Add(_line.ToString());
            _line.Clear();
        }
    }
}

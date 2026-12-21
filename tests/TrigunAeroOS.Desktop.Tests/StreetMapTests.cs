using System.Globalization;
using System.IO;
using System.Net;
using System.Net.Sockets;
using System.Text;
using System.Windows;
using System.Windows.Media;
using Microsoft.Data.Sqlite;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using TrigunAeroOS.Desktop.Composition;
using TrigunAeroOS.Desktop.Controls;
using TrigunAeroOS.Desktop.ViewModels;
using TrigunAeroOS.Desktop.ViewModels.Pages;
using TrigunAeroOS.Desktop.Views;
using Xunit.Abstractions;

namespace TrigunAeroOS.Desktop.Tests;

/// <summary>
/// End-to-end check of the street map (ADR-0018) against the real OpenStreetMap tile server,
/// requested by the owner on 2026-12-21 ("test the app and let me know map is working"). The app
/// is started as users start it; a mission is planned over a city, and a drone is "flown" over it
/// by sending real MAVLink 2 packets to the app's UDP port, so the vehicle, its trail and the
/// streets under them are all on screen. It checks that tiles are downloaded into the cache, that
/// zooming in fetches finer tiles, that a restart shows the same place from the cache with no new
/// downloads, and saves screenshots. Needs the internet, so it runs only when
/// TRIGUN_MAP_TEST_DIR is set (the "Street map check" workflow); normal test runs skip it.
/// </summary>
public sealed class StreetMapTests(ITestOutputHelper output) : IDisposable
{
    // Central Chennai: a dense street grid, so tiles visibly show streets (the simulator's home
    // at 10° N 20° E is open desert, where a correct map looks like plain land).
    private const double CentreLatitude = 13.0827;
    private const double CentreLongitude = 80.2707;
    private const double MetresPerDegree = 111_320.0;
    private const int UdpPort = 14571;

    private readonly string _root = Directory.CreateTempSubdirectory("trigun-map-").FullName;

    [Fact]
    public void Street_map_downloads_tiles_draws_the_drone_and_works_from_the_cache() => WpfThread.Run(async () =>
    {
        var directory = Environment.GetEnvironmentVariable("TRIGUN_MAP_TEST_DIR");
        if (string.IsNullOrWhiteSpace(directory))
        {
            return;
        }

        Directory.CreateDirectory(directory);
        var settingsDirectory = WriteSettings();

        // ---- First start: online.
        var host = HostFactory.Create(settingsDirectory, _root);
        await host.StartAsync();
        await AppStartup.RunAsync(host.Services);
        var (window, shell) = await ShowAsync(host);

        Assert.True(shell.Basemap.IsAvailable, "MapTiles:Enabled should be true by default.");
        shell.Basemap.ShowStreetCommand.Execute(null);
        Assert.True(shell.Basemap.IsStreet);

        // A mission over the city.
        var planner = await OpenAsync<MissionPlannerViewModel>(shell, Section.MissionPlanner);
        planner.NewMissionName = "City survey";
        await planner.CreateCommand.ExecuteAsync(null);
        await SettleAsync(shell);
        foreach (var (north, east) in new[] { (0.0, 0.0), (250.0, -150.0), (350.0, 200.0), (50.0, 380.0), (-200.0, 150.0) })
        {
            planner.AddWaypointCommand.Execute(null);
            var row = planner.Waypoints[^1];
            var (lat, lon) = Offset(north, east);
            row.Latitude = lat.ToString("F6", CultureInfo.InvariantCulture);
            row.Longitude = lon.ToString("F6", CultureInfo.InvariantCulture);
            row.Altitude = "60";
            row.Speed = "8";
        }

        await planner.SaveCommand.ExecuteAsync(null);
        Assert.Equal(5, planner.Waypoints.Count);

        var plannerTiles = await WaitForTilesAsync(shell, minimum: 4);
        output.WriteLine($"Mission Planner: {plannerTiles} tiles in the cache");
        Assert.True(plannerTiles >= 4, $"Expected street tiles to download for the Mission Planner map, found {plannerTiles}.");
        await CaptureAsync(window, directory, "map-01-mission-planner-street");

        // A drone over the city: real MAVLink 2 packets into the app's UDP link.
        using var drone = new FakeMavlinkDrone(UdpPort, CentreLatitude, CentreLongitude);
        var operations = await OpenAsync<FlightOperationsViewModel>(shell, Section.FlightOperations);
        operations.SelectedSource = FlightOperationsViewModel.UdpSource;
        operations.UdpPort = UdpPort.ToString(CultureInfo.InvariantCulture);
        await operations.ConnectCommand.ExecuteAsync(null);
        Assert.Equal("Connection: Connected", operations.Message);
        drone.Start();

        var control = await OpenAsync<MissionControlViewModel>(shell, Section.MissionControl);
        for (var i = 0; i < 48; i++)
        {
            await Task.Delay(250);
            await shell.TickAsync();
        }

        Assert.NotEqual(MissionControlViewModel.NoVehicle, control.VehicleName);
        Assert.NotNull(control.Scene.Vehicle);
        Assert.True(shell.Live.Track.Count >= 10, $"Expected a trail on the map, got {shell.Live.Track.Count} points.");
        var (vehicleLat, vehicleLon) = control.Scene.Vehicle!.Value;
        Assert.InRange(vehicleLat, CentreLatitude - 0.01, CentreLatitude + 0.01);
        Assert.InRange(vehicleLon, CentreLongitude - 0.01, CentreLongitude + 0.01);
        output.WriteLine($"Vehicle '{control.VehicleName}' at {vehicleLat:F5}, {vehicleLon:F5}; trail {shell.Live.Track.Count} points");

        var controlTiles = await WaitForTilesAsync(shell, minimum: plannerTiles);
        await CaptureAsync(window, directory, "map-02-mission-control-drone-and-trail");

        // Zoom in on Mission Control: finer tiles are fetched and drawn.
        var map = FindMap(window);
        for (var i = 0; i < 3; i++)
        {
            map.ZoomIn();
        }

        await WpfThread.Settle();
        var zoomedTiles = await WaitForTilesAsync(shell, minimum: controlTiles + 1);
        output.WriteLine($"Mission Control: {controlTiles} tiles, after zooming in {zoomedTiles}");
        Assert.True(zoomedTiles > controlTiles, "Zooming in should download finer tiles.");
        await CaptureAsync(window, directory, "map-03-mission-control-zoomed-in");

        map.Fit();
        shell.Basemap.ShowPlainCommand.Execute(null);
        Assert.False(shell.Basemap.IsStreet);
        await WpfThread.Settle();
        await CaptureAsync(window, directory, "map-04-mission-control-plain");
        shell.Basemap.ShowStreetCommand.Execute(null);

        drone.Stop();
        operations = await OpenAsync<FlightOperationsViewModel>(shell, Section.FlightOperations);
        await operations.DisconnectCommand.ExecuteAsync(null);
        window.Close();
        await AppShutdown.RunAsync(host, logger: null);

        // ---- Second start: the same place comes from the tile cache, with no new downloads.
        var cached = CountTiles();
        var again = HostFactory.Create(settingsDirectory, _root);
        await again.StartAsync();
        await AppStartup.RunAsync(again.Services);
        (window, shell) = await ShowAsync(again);
        Assert.True(shell.Basemap.IsStreet, "The Street choice should be remembered.");
        await OpenAsync<MissionPlannerViewModel>(shell, Section.MissionPlanner);
        await Task.Delay(3000);
        await WpfThread.Settle();
        var afterRestart = CountTiles();
        output.WriteLine($"Restart: {cached} tiles cached before, {afterRestart} after reopening the planner");
        Assert.Equal(cached, afterRestart);
        await CaptureAsync(window, directory, "map-05-mission-planner-after-restart-from-cache");
        window.Close();
        await AppShutdown.RunAsync(again, logger: null);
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

    private static (double Latitude, double Longitude) Offset(double northMetres, double eastMetres) =>
        (CentreLatitude + (northMetres / MetresPerDegree),
         CentreLongitude + (eastMetres / (MetresPerDegree * Math.Cos(CentreLatitude * Math.PI / 180))));

    private static async Task<(ShellWindow Window, ShellViewModel Shell)> ShowAsync(IHost host)
    {
        var window = host.Services.GetRequiredService<ShellWindow>();
        var shell = host.Services.GetRequiredService<ShellViewModel>();
        window.ShowActivated = false;
        window.Width = 1440;
        window.Height = 900;
        window.Show();
        await shell.InitializeAsync();
        await WpfThread.Settle();
        return (window, shell);
    }

    private static MapView FindMap(DependencyObject root)
    {
        var pending = new Queue<DependencyObject>([root]);
        while (pending.Count > 0)
        {
            var node = pending.Dequeue();
            if (node is MapView { IsVisible: true } map)
            {
                return map;
            }

            for (var i = 0; i < VisualTreeHelper.GetChildrenCount(node); i++)
            {
                pending.Enqueue(VisualTreeHelper.GetChild(node, i));
            }
        }

        throw new InvalidOperationException("No visible map on this screen.");
    }

    /// <summary>Waits (up to 45 s) until at least <paramref name="minimum"/> tiles are cached and downloads have stopped.</summary>
    private async Task<int> WaitForTilesAsync(ShellViewModel shell, int minimum)
    {
        var last = -1;
        var steady = 0;
        for (var i = 0; i < 180; i++)
        {
            await Task.Delay(250);
            await shell.TickAsync();
            await WpfThread.Settle();
            var count = CountTiles();
            steady = count == last ? steady + 1 : 0;
            last = count;
            if (count >= minimum && steady >= 8)
            {
                break;
            }
        }

        return last;
    }

    private int CountTiles() =>
        Directory.Exists(_root) ? Directory.EnumerateFiles(_root, "*.tile", SearchOption.AllDirectories).Count() : 0;

    private static async Task<T> OpenAsync<T>(ShellViewModel shell, Section section)
        where T : PageViewModel
    {
        await shell.NavigateAsync(section);
        await SettleAsync(shell);
        return Assert.IsType<T>(shell.CurrentPage);
    }

    private static async Task SettleAsync(ShellViewModel shell)
    {
        for (var i = 0; i < 20 && shell.CurrentPage?.IsBusy == true; i++)
        {
            await Task.Delay(50);
        }

        await WpfThread.Settle();
    }

    private static async Task CaptureAsync(Window window, string directory, string name)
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
        }

        const double Scale = 1.5;
        var bitmap = new System.Windows.Media.Imaging.RenderTargetBitmap(
            (int)Math.Ceiling(size.Width * Scale), (int)Math.Ceiling(size.Height * Scale), 96 * Scale, 96 * Scale, PixelFormats.Pbgra32);
        bitmap.Render(visual);
        var encoder = new System.Windows.Media.Imaging.PngBitmapEncoder();
        encoder.Frames.Add(System.Windows.Media.Imaging.BitmapFrame.Create(bitmap));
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
                "Telemetry": { "UdpBindAddress": "127.0.0.1" }
              }
            }
            """, new UTF8Encoding(false));
        return settings;
    }

    /// <summary>
    /// A stand-in ArduPilot quadcopter: sends MAVLink 2 HEARTBEAT, SYS_STATUS, ATTITUDE,
    /// GLOBAL_POSITION_INT and VFR_HUD over UDP at 10 Hz while flying a 150 m circle.
    /// </summary>
    private sealed class FakeMavlinkDrone(int port, double centreLatitude, double centreLongitude) : IDisposable
    {
        private const double Radius = 150;
        private const double SecondsPerLap = 40;
        private readonly UdpClient _udp = new();
        private readonly IPEndPoint _app = new(IPAddress.Loopback, port);
        private CancellationTokenSource? _stop;
        private Task? _loop;
        private byte _sequence;

        public void Start()
        {
            _stop = new CancellationTokenSource();
            var token = _stop.Token;
            _loop = Task.Run(() => RunAsync(token), token);
        }

        public void Stop()
        {
            _stop?.Cancel();
            try
            {
                _loop?.Wait(TimeSpan.FromSeconds(2));
            }
            catch (AggregateException)
            {
                // Cancelled.
            }
        }

        public void Dispose()
        {
            Stop();
            _stop?.Dispose();
            _udp.Dispose();
        }

        private async Task RunAsync(CancellationToken token)
        {
            var started = DateTime.UtcNow;
            for (var tick = 0; !token.IsCancellationRequested; tick++)
            {
                var t = (DateTime.UtcNow - started).TotalSeconds;
                var angle = 2 * Math.PI * t / SecondsPerLap;
                var north = Radius * Math.Sin(angle);
                var east = Radius * (1 - Math.Cos(angle));
                var lat = centreLatitude + (north / MetresPerDegree);
                var lon = centreLongitude + (east / (MetresPerDegree * Math.Cos(centreLatitude * Math.PI / 180)));
                var speed = 2 * Math.PI * Radius / SecondsPerLap;
                var vn = speed * Math.Cos(angle);
                var ve = speed * Math.Sin(angle);
                var heading = ((Math.Atan2(ve, vn) * 180 / Math.PI) + 360) % 360;
                var bootMs = (uint)(t * 1000);

                if (tick % 10 == 0)
                {
                    await SendAsync(0, 50, Heartbeat(), token);
                    await SendAsync(1, 124, SysStatus(), token);
                }

                await SendAsync(30, 39, Attitude(bootMs, heading), token);
                await SendAsync(33, 104, Position(bootMs, lat, lon, vn, ve, heading), token);
                await SendAsync(74, 20, VfrHud(speed, heading), token);
                await Task.Delay(100, token).ConfigureAwait(false);
            }
        }

        private static byte[] Heartbeat()
        {
            // custom_mode 5 (Loiter), MAV_TYPE_QUADROTOR, MAV_AUTOPILOT_ARDUPILOTMEGA, armed + custom mode, ACTIVE, version 3.
            var p = new byte[9];
            BitConverter.GetBytes(5u).CopyTo(p, 0);
            p[4] = 2;
            p[5] = 3;
            p[6] = 0x81;
            p[7] = 4;
            p[8] = 3;
            return p;
        }

        private static byte[] SysStatus()
        {
            var p = new byte[31];
            BitConverter.GetBytes((ushort)15800).CopyTo(p, 14); // 15.8 V
            BitConverter.GetBytes((short)-1).CopyTo(p, 16);
            p[30] = 82; // 82 %
            return p;
        }

        private static byte[] Attitude(uint bootMs, double headingDegrees)
        {
            var p = new byte[28];
            BitConverter.GetBytes(bootMs).CopyTo(p, 0);
            BitConverter.GetBytes(0.08f).CopyTo(p, 4);
            BitConverter.GetBytes(-0.03f).CopyTo(p, 8);
            BitConverter.GetBytes((float)(headingDegrees * Math.PI / 180)).CopyTo(p, 12);
            return p;
        }

        private static byte[] Position(uint bootMs, double lat, double lon, double vn, double ve, double heading)
        {
            var p = new byte[28];
            BitConverter.GetBytes(bootMs).CopyTo(p, 0);
            BitConverter.GetBytes((int)Math.Round(lat * 1e7)).CopyTo(p, 4);
            BitConverter.GetBytes((int)Math.Round(lon * 1e7)).CopyTo(p, 8);
            BitConverter.GetBytes(66_000).CopyTo(p, 12); // 66 m MSL
            BitConverter.GetBytes(60_000).CopyTo(p, 16); // 60 m above home
            BitConverter.GetBytes((short)Math.Round(vn * 100)).CopyTo(p, 20);
            BitConverter.GetBytes((short)Math.Round(ve * 100)).CopyTo(p, 22);
            BitConverter.GetBytes((short)0).CopyTo(p, 24);
            BitConverter.GetBytes((ushort)Math.Round(heading * 100)).CopyTo(p, 26);
            return p;
        }

        private static byte[] VfrHud(double speed, double heading)
        {
            var p = new byte[20];
            BitConverter.GetBytes((float)speed).CopyTo(p, 0);
            BitConverter.GetBytes((float)speed).CopyTo(p, 4);
            BitConverter.GetBytes(66f).CopyTo(p, 8);
            BitConverter.GetBytes(0f).CopyTo(p, 12);
            BitConverter.GetBytes((short)Math.Round(heading)).CopyTo(p, 16);
            BitConverter.GetBytes((ushort)45).CopyTo(p, 18);
            return p;
        }

        private async Task SendAsync(uint messageId, byte crcExtra, byte[] payload, CancellationToken token)
        {
            // MAVLink 2 frame from system 1, component 1.
            var frame = new byte[10 + payload.Length + 2];
            frame[0] = 0xFD;
            frame[1] = (byte)payload.Length;
            frame[4] = _sequence++;
            frame[5] = 1;
            frame[6] = 1;
            frame[7] = (byte)messageId;
            frame[8] = (byte)(messageId >> 8);
            frame[9] = (byte)(messageId >> 16);
            payload.CopyTo(frame, 10);
            var crc = Crc(frame.AsSpan(1, 9 + payload.Length), crcExtra);
            frame[^2] = (byte)crc;
            frame[^1] = (byte)(crc >> 8);
            await _udp.SendAsync(frame, _app, token).ConfigureAwait(false);
        }

        /// <summary>CRC-16/MCRF4XX (X.25) as MAVLink uses it, then CRC_EXTRA.</summary>
        private static ushort Crc(ReadOnlySpan<byte> data, byte crcExtra)
        {
            ushort crc = 0xFFFF;
            foreach (var b in data)
            {
                crc = Accumulate(crc, b);
            }

            return Accumulate(crc, crcExtra);
        }

        private static ushort Accumulate(ushort crc, byte b)
        {
            var tmp = (byte)(b ^ (byte)(crc & 0xFF));
            tmp ^= (byte)(tmp << 4);
            return (ushort)((crc >> 8) ^ (tmp << 8) ^ (tmp << 3) ^ (tmp >> 4));
        }
    }
}

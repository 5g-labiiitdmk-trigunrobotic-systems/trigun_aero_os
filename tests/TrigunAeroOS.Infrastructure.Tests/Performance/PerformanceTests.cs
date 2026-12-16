using System.Diagnostics;
using System.Globalization;
using System.Text;
using Microsoft.Extensions.Options;
using TrigunAeroOS.Application.Abstractions.Persistence;
using TrigunAeroOS.Application.Abstractions.Telemetry;
using TrigunAeroOS.Application.FlightLogs;
using TrigunAeroOS.Application.Maps;
using TrigunAeroOS.Application.Missions;
using TrigunAeroOS.Application.Settings;
using TrigunAeroOS.Domain.Audit;
using TrigunAeroOS.Domain.Common;
using TrigunAeroOS.Domain.Connections;
using TrigunAeroOS.Domain.FlightSessions;
using TrigunAeroOS.Domain.Geofences;
using TrigunAeroOS.Domain.Missions;
using TrigunAeroOS.Infrastructure.Gis;
using TrigunAeroOS.Infrastructure.Telemetry.Transports;
using TrigunAeroOS.Infrastructure.Tests.FlightLogs;
using TrigunAeroOS.Infrastructure.Tests.Persistence;
using Xunit.Abstractions;
using static TrigunAeroOS.Infrastructure.Tests.FlightLogs.FlightRig;

namespace TrigunAeroOS.Infrastructure.Tests.Performance;

/// <summary>
/// Phase 8 measurements against the blueprint 12 targets. Each test prints its numbers (the
/// performance report quotes them) and fails only when a target is clearly missed, with
/// headroom for slow CI machines. Data volumes are stated in each test.
/// </summary>
[Collection(RunAlone.Name)]
public sealed class PerformanceTests(ITestOutputHelper output)
{
    /// <summary>Blueprint 12: "Under 200 ms for typical indexed queries".</summary>
    private static readonly TimeSpan QueryTarget = TimeSpan.FromMilliseconds(200);

    [Fact]
    [Trait("Category", "Performance")]
    public async Task Telemetry_reaches_the_screen_well_inside_one_display_frame()
    {
        // 2 ms bursts: fifty times the simulator's production rate, recorded while a display reads.
        await using var rig = await FlightRig.CreateAsync(simulator: new SimulatorOptions { TickInterval = TimeSpan.FromMilliseconds(2) });
        using var display = await rig.Telemetry.SubscribeAsync(Ct);
        var latencies = new List<double>(capacity: 100_000);
        using var stop = new CancellationTokenSource();
        var reader = Task.Run(async () =>
        {
            try
            {
                await foreach (var sample in display.Reader.ReadAllAsync(stop.Token))
                {
                    latencies.Add((DateTimeOffset.UtcNow - sample.ReceivedAtUtc).TotalMilliseconds);
                }
            }
            catch (OperationCanceledException)
            {
                // End of the run.
            }
        });

        Assert.Equal(ConnectionState.Connected, await rig.Telemetry.ConnectAsync(new TransportProfile(TransportKind.Simulator), Ct));
        await rig.Recorder.StartAsync(rig.VehicleId, FlightSessionSource.Simulator, Ct);
        var clock = Stopwatch.StartNew();
        await Task.Delay(TimeSpan.FromSeconds(5));
        var status = await rig.Recorder.StopAsync(Ct);
        var seconds = clock.Elapsed.TotalSeconds;
        await rig.Telemetry.DisconnectAsync(Ct);
        await stop.CancelAsync();
        await reader;

        var counters = rig.Telemetry.Diagnostics.Read();
        latencies.Sort();
        output.WriteLine(Inv($"Telemetry: {latencies.Count / seconds:F0} samples/s displayed, {status.RecordsWritten / seconds:F0} records/s recorded, latency p50 {Pct(latencies, 50):F2} ms, p95 {Pct(latencies, 95):F2} ms, p99 {Pct(latencies, 99):F2} ms, max {latencies[^1]:F1} ms; subscriber drops {counters.SubscriberDrops}, recorder dropped {status.RecordsDropped}"));

        // A 10 Hz display has 100 ms per frame. Ninety-five percent of samples must arrive well inside one.
        Assert.True(Pct(latencies, 95) < 50, "Display latency p95 above 50 ms.");
        Assert.Equal(0, status.RecordsDropped);
    }

    [Fact]
    [Trait("Category", "Performance")]
    public async Task Typical_queries_stay_under_200_ms_with_a_large_history()
    {
        await using var rig = await FlightRig.CreateAsync();
        var seed = Stopwatch.StartNew();

        // 200 short flights of 1,000 records, one 5.5-hour flight at 10 Hz (200,000 records) and 50,000 audit events.
        for (var f = 0; f < 200; f++)
        {
            var start = TestDatabase.T0.AddHours(-f);
            await rig.SeedSessionAsync(Enumerable.Range(0, 1_000).Select(i => Sample(start.AddMilliseconds(100 * i))));
        }

        var longFlight = await rig.SeedSessionAsync(Enumerable.Range(0, 200_000).Select(i => Sample(TestDatabase.T0.AddMilliseconds(100 * i), lat: 10 + (i * 1e-7))));
        await using (var uow = await rig.Harness.Db.UnitOfWork.BeginAsync(Ct))
        {
            for (var i = 0; i < 50_000; i++)
            {
                var type = (i % 4) switch { 0 => "flight_session.recording_started", 1 => "mission.updated", 2 => "auth.signed_in", _ => "vehicle.updated" };
                await uow.AuditEvents.AppendAsync(AuditEvent.Create(Guid.NewGuid(), null, type, "entity", i.ToString(CultureInfo.InvariantCulture), TestDatabase.T0.AddSeconds(-i)), Ct);
            }

            await uow.CommitAsync(Ct);
        }

        output.WriteLine(Inv($"Seeded 400,000 telemetry records, 201 flights and 50,000 audit events in {seed.Elapsed.TotalSeconds:F1} s."));

        var results = new List<(string Name, double Ms)>
        {
            ("Flight history, newest page of 100", await TimeAsync(u => u.FlightSessions.ListAsync(PageRequest.First(), Ct))),
            ("Flight history filtered by vehicle and status", await TimeAsync(u => u.FlightSessions.SearchAsync(new FlightSessionQuery { VehicleId = rig.VehicleId, Status = FlightSessionStatus.Completed }, PageRequest.First(), Ct))),
            ("5,000 records from the middle of the long flight", await TimeAsync(u => u.FlightRecords.ReadAsync(longFlight, 100_000, 5_000, Ct))),
            ("Replay page of 500 from the long flight", await TimeAsync(u => u.FlightRecords.ReadForReplayAsync(longFlight, null, 500, Ct))),
            ("Audit log, last 30 days, first page", await TimeAsync(u => u.AuditEvents.ListAsync(TestDatabase.T0.AddDays(-30), TestDatabase.T0.AddDays(1), PageRequest.First(), Ct))),
            ("Audit search by event type prefix", await TimeAsync(u => u.AuditEvents.SearchAsync(new AuditQuery(TestDatabase.T0.AddDays(-30), TestDatabase.T0.AddDays(1)) { EventTypePrefix = "flight_session." }, PageRequest.First(), Ct))),
        };

        // Not an indexed lookup: reads every record of the flight once, for the Analytics summary.
        var summary = await TimeAsync(u => u.FlightRecords.SummarizeAsync(longFlight, Ct));

        foreach (var (name, ms) in results)
        {
            output.WriteLine(Inv($"{name}: {ms:F1} ms"));
        }

        output.WriteLine(Inv($"Summary of the 200,000-record flight (full scan): {summary:F1} ms"));
        Assert.All(results, r => Assert.True(r.Ms < QueryTarget.TotalMilliseconds, $"{r.Name} took {r.Ms:F1} ms."));
        Assert.True(summary < 2_000, $"The flight summary took {summary:F1} ms.");

        // Median of five warm runs, so one slow CI scheduling hiccup does not decide the result.
        async Task<double> TimeAsync<T>(Func<IUnitOfWork, Task<T>> query)
        {
            var times = new List<double>();
            for (var run = 0; run < 6; run++)
            {
                var watch = Stopwatch.StartNew();
                await using var uow = await rig.Harness.Db.UnitOfWork.BeginAsync(Ct);
                await query(uow);
                if (run > 0)
                {
                    times.Add(watch.Elapsed.TotalMilliseconds);
                }
            }

            times.Sort();
            return times[times.Count / 2];
        }
    }

    [Fact]
    [Trait("Category", "Performance")]
    public async Task Geofence_checks_and_geojson_import_stay_interactive_at_their_limits()
    {
        await using var rig = await FlightRig.CreateAsync();
        var geometry = new NtsGeometryService();
        var missions = new MissionService(rig.Harness.Db.UnitOfWork, rig.Harness.Desk.Authorization, geometry, rig.Harness.Clock);
        var geofences = new GeofenceService(rig.Harness.Db.UnitOfWork, rig.Harness.Desk.Authorization, geometry, rig.Harness.Clock);

        // The largest mission allowed (10,000 waypoints) in a lawnmower pattern, against ten zones
        // of 2,000 corners each: one inclusion around everything and nine small exclusions beside the route.
        var mission = await missions.CreateAsync("Large survey", rig.VehicleId, Ct);
        var waypoints = Enumerable.Range(0, Mission.MaxWaypoints)
            .Select(i => new Waypoint(new GeoCoordinate(10 + ((i / 100) * 0.0005), 20 + ((i / 100 % 2 == 0 ? i % 100 : 99 - (i % 100)) * 0.0005)), 50, AltitudeReference.RelativeToHome, 10))
            .ToList();
        await missions.SetWaypointsAsync(mission, waypoints, Ct);
        Assert.True((await geofences.CreateAsync(mission, new GeofenceInput("Site", GeofenceZoneType.Inclusion, Circle(10.025, 20.025, 0.08, 2_000), null, "Perf test"), Ct)).Succeeded);
        for (var z = 0; z < 9; z++)
        {
            Assert.True((await geofences.CreateAsync(mission, new GeofenceInput("No-fly " + z, GeofenceZoneType.Exclusion, Circle(9.9 + (z * 0.005), 20.2, 0.001, 2_000), null, "Perf test"), Ct)).Succeeded);
        }

        var watch = Stopwatch.StartNew();
        var result = await missions.ValidateAsync(mission, Ct);
        var validateMs = watch.Elapsed.TotalMilliseconds;
        Assert.True(result.IsValid, string.Join("; ", result.Errors.Select(e => e.Code)));

        // Close to the 100,000-feature limit (about 22 MB), under the default 50 MB size limit.
        var folder = Directory.CreateTempSubdirectory("trigun-perf-gis-").FullName;
        try
        {
            var file = Path.Combine(folder, "parcels.geojson");
            var bytes = WriteLargeGeoJson(file, targetBytes: 25 * 1024 * 1024, maxFeatures: 99_000);
            var maps = new MapLayerService(rig.Harness.Db.UnitOfWork, rig.Harness.Desk.Authorization, new GeoJsonFileInspector(Options.Create(new AppSettings())), new MapFileStore(rig.Harness.Db.Paths), rig.Harness.Clock);
            watch.Restart();
            var import = await maps.ImportAsync(file, "Parcels", Ct);
            var importMs = watch.Elapsed.TotalMilliseconds;
            Assert.True(import.Succeeded, string.Join("; ", import.Inspection.Errors));

            output.WriteLine(Inv($"Validation of 10,000 waypoints against 10 zones of 2,000 corners: {validateMs:F0} ms"));
            output.WriteLine(Inv($"Import of a {bytes / 1024.0 / 1024.0:F1} MB GeoJSON file: {importMs:F0} ms ({import.Inspection.FeatureCount:N0} features)"));
            Assert.True(validateMs < 10_000, "Validation at the limits took longer than 10 s.");
            Assert.True(importMs < 30_000, "An import near the feature limit took longer than 30 s.");
        }
        finally
        {
            Directory.Delete(folder, recursive: true);
        }
    }

    private static GeoCoordinate[] Circle(double lat, double lon, double radiusDegrees, int corners)
    {
        var ring = Enumerable.Range(0, corners)
            .Select(i => 2 * Math.PI * i / corners)
            .Select(a => new GeoCoordinate(lat + (radiusDegrees * Math.Sin(a)), lon + (radiusDegrees * Math.Cos(a))))
            .ToList();
        ring.Add(ring[0]);
        return [.. ring];
    }

    private static long WriteLargeGeoJson(string path, long targetBytes, int maxFeatures)
    {
        using var writer = new StreamWriter(path, append: false, new UTF8Encoding(false));
        writer.Write("""{"type":"FeatureCollection","features":[""");
        var n = 0;
        while (writer.BaseStream.Length < targetBytes && n < maxFeatures)
        {
            var lat = 10 + (n / 1000 * 0.001);
            var lon = 20 + (n % 1000 * 0.001);
            writer.Write(n == 0 ? string.Empty : ",");
            writer.Write(Inv($$$"""{"type":"Feature","properties":{"id":{{{n}}},"name":"parcel {{{n}}}"},"geometry":{"type":"Polygon","coordinates":[[[{{{lon:F6}}},{{{lat:F6}}}],[{{{lon + 0.0009:F6}}},{{{lat:F6}}}],[{{{lon + 0.0009:F6}}},{{{lat + 0.0009:F6}}}],[{{{lon:F6}}},{{{lat + 0.0009:F6}}}],[{{{lon:F6}}},{{{lat:F6}}}]]]}}"""));
            n++;
            if (n % 1000 == 0)
            {
                writer.Flush();
            }
        }

        writer.Write("]}");
        writer.Flush();
        return writer.BaseStream.Length;
    }

    private static double Pct(List<double> sorted, int percentile) =>
        sorted.Count == 0 ? double.NaN : sorted[Math.Min(sorted.Count - 1, (int)Math.Ceiling(percentile / 100.0 * sorted.Count) - 1)];

    private static string Inv(FormattableString text) => text.ToString(CultureInfo.InvariantCulture);
}

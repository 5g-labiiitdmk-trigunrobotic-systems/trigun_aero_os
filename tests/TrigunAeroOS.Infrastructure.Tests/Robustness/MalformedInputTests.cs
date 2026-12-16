using System.Text;
using Microsoft.Extensions.Options;
using TrigunAeroOS.Application.FlightLogs;
using TrigunAeroOS.Application.Missions;
using TrigunAeroOS.Application.Settings;
using TrigunAeroOS.Domain.FlightSessions;
using TrigunAeroOS.Domain.Telemetry;
using TrigunAeroOS.Infrastructure.Gis;

namespace TrigunAeroOS.Infrastructure.Tests.Robustness;

/// <summary>
/// Phase 7: files from outside are hostile until checked. Every reader must turn a broken file
/// into plain error messages, never an unhandled exception, a hang or a half-imported result.
/// Hand-written cases cover each rule; seeded random mutations of valid files cover the rest.
/// The seeds are fixed, so a failure always reproduces.
/// </summary>
public sealed class MalformedInputTests : IDisposable
{
    private const int Mutations = 400;
    private readonly string _dir = Directory.CreateTempSubdirectory("trigun-malformed-").FullName;

    // ---------- Mission files (docs/formats/mission-v1.md) ----------

    private const string ValidMission = """
        {
          "format": "trigun-mission",
          "formatVersion": 1,
          "name": "Survey A",
          "vehicleName": "Quad 1",
          "exportedAtUtc": "2026-12-05T09:00:00+00:00",
          "waypoints": [
            { "sequence": 0, "latitude": 10.0, "longitude": 20.0, "altitudeMeters": 50, "altitudeReference": "RelativeToHome", "speedMetersPerSecond": 10 },
            { "sequence": 1, "latitude": 10.001, "longitude": 20.0 }
          ]
        }
        """;

    [Fact]
    public void A_valid_mission_file_reads()
    {
        var (mission, errors) = MissionFileFormat.Read(ValidMission);
        Assert.Empty(errors);
        Assert.Equal(2, mission!.Waypoints.Count);
    }

    [Theory]
    [InlineData("", "empty")]
    [InlineData("   ", "empty")]
    [InlineData("null", "")]
    [InlineData("[]", "")]
    [InlineData("{", "")]
    [InlineData("{\"format\":\"something-else\",\"formatVersion\":1,\"name\":\"x\",\"waypoints\":[]}", "")]
    [InlineData("{\"format\":\"trigun-mission\",\"formatVersion\":2,\"name\":\"x\",\"waypoints\":[]}", "")]
    [InlineData("{\"format\":\"trigun-mission\",\"formatVersion\":1,\"name\":\"x\",\"waypoints\":[null]}", "empty")]
    [InlineData("{\"format\":\"trigun-mission\",\"formatVersion\":1,\"name\":\"x\",\"waypoints\":[{\"sequence\":0,\"latitude\":91,\"longitude\":0}]}", "")]
    [InlineData("{\"format\":\"trigun-mission\",\"formatVersion\":1,\"name\":\"x\",\"waypoints\":[{\"sequence\":0,\"latitude\":\"NaN\",\"longitude\":0}]}", "")]
    [InlineData("{\"format\":\"trigun-mission\",\"formatVersion\":1,\"name\":\"x\",\"waypoints\":[{\"sequence\":1,\"latitude\":1,\"longitude\":0}]}", "")]
    [InlineData("{\"format\":\"trigun-mission\",\"formatVersion\":1,\"name\":\"x\",\"waypoints\":[{\"sequence\":0,\"latitude\":1,\"longitude\":0,\"command\":\"arm\"}]}", "")]
    [InlineData("{\"format\":\"trigun-mission\",\"formatVersion\":1,\"name\":\"\",\"waypoints\":[]}", "")]
    public void Broken_mission_files_give_errors_not_exceptions(string json, string expectedWord)
    {
        var (mission, errors) = MissionFileFormat.Read(json);
        Assert.Null(mission);
        Assert.NotEmpty(errors);
        Assert.All(errors, e => Assert.False(string.IsNullOrWhiteSpace(e)));
        if (expectedWord.Length > 0)
        {
            Assert.Contains(errors, e => e.Contains(expectedWord, StringComparison.OrdinalIgnoreCase));
        }
    }

    [Fact]
    public void Too_many_waypoints_are_refused()
    {
        var waypoints = string.Join(",", Enumerable.Range(0, TrigunAeroOS.Domain.Missions.Mission.MaxWaypoints + 1).Select(i => $"{{\"sequence\":{i},\"latitude\":10,\"longitude\":20}}"));
        var (mission, errors) = MissionFileFormat.Read("{\"format\":\"trigun-mission\",\"formatVersion\":1,\"name\":\"x\",\"waypoints\":[" + waypoints + "]}");
        Assert.Null(mission);
        Assert.Contains(errors, e => e.Contains("waypoints", StringComparison.OrdinalIgnoreCase));
    }

    [Fact]
    public void Deeply_nested_json_is_refused_without_a_stack_overflow()
    {
        var (mission, errors) = MissionFileFormat.Read(new string('[', 100_000) + new string(']', 100_000));
        Assert.Null(mission);
        Assert.NotEmpty(errors);
    }

    [Fact]
    public void Randomly_damaged_mission_files_never_throw()
    {
        foreach (var damaged in Mutate(ValidMission, seed: 7001))
        {
            var (mission, errors) = MissionFileFormat.Read(damaged);
            Assert.True(mission is null ^ errors.Count == 0, "Either a mission or errors, never both or neither.");
            if (mission is not null)
            {
                Assert.All(mission.Waypoints, w => Assert.InRange(w.Coordinate.Latitude, -90, 90));
            }
        }
    }

    // ---------- Flight exports (docs/formats/trigun-flight-v1.md, flight-csv-v1.md) ----------

    [Fact]
    public void Valid_flight_files_round_trip()
    {
        var (native, csv, sessionId) = ValidFlightFiles();
        var (header, records, errors) = FlightFileFormat.ReadNative(new StringReader(native));
        Assert.Empty(errors);
        Assert.Equal(3, records.Count);
        Assert.Equal(sessionId, header!.SessionId);

        var (csvRecords, csvErrors) = FlightFileFormat.ReadCsv(new StringReader(csv), sessionId);
        Assert.Empty(csvErrors);
        Assert.Equal(records.Count, csvRecords.Count);
    }

    [Theory]
    [InlineData("")]
    [InlineData("not json")]
    [InlineData("{\"format\":\"other\",\"formatVersion\":1}")]
    [InlineData("{\"format\":\"trigun-flight\",\"formatVersion\":99}")]
    public void Broken_native_headers_give_errors(string firstLine)
    {
        var (header, records, errors) = FlightFileFormat.ReadNative(new StringReader(firstLine));
        Assert.Null(header);
        Assert.Empty(records);
        Assert.NotEmpty(errors);
    }

    [Fact]
    public void Native_files_with_wrong_order_wrong_count_or_bad_lines_give_errors()
    {
        var (native, _, _) = ValidFlightFiles();
        var lines = native.Split('\n', StringSplitOptions.RemoveEmptyEntries);

        // Records out of order.
        Assert.NotEmpty(FlightFileFormat.ReadNative(new StringReader(string.Join('\n', lines[0], lines[2], lines[1], lines[3]))).Errors);

        // A record missing: the header's count no longer matches.
        Assert.Contains(FlightFileFormat.ReadNative(new StringReader(string.Join('\n', lines[..3]))).Errors, e => e.Contains("records", StringComparison.Ordinal));

        // A broken record line.
        Assert.NotEmpty(FlightFileFormat.ReadNative(new StringReader(string.Join('\n', lines[0], lines[1], "{\"index\":", lines[3]))).Errors);

        // Blank lines are tolerated.
        Assert.Empty(FlightFileFormat.ReadNative(new StringReader(string.Join("\n\n", lines))).Errors);
    }

    [Fact]
    public void Csv_files_with_a_wrong_header_wrong_columns_or_bad_numbers_give_errors()
    {
        var (_, csv, sessionId) = ValidFlightFiles();
        var lines = csv.Split('\n', StringSplitOptions.RemoveEmptyEntries).Select(l => l.TrimEnd('\r')).ToArray();

        Assert.NotEmpty(FlightFileFormat.ReadCsv(new StringReader("a,b,c\n" + lines[1]), sessionId).Errors);
        Assert.NotEmpty(FlightFileFormat.ReadCsv(new StringReader(lines[0] + "\n1,2,3"), sessionId).Errors);
        Assert.NotEmpty(FlightFileFormat.ReadCsv(new StringReader(string.Join('\n', lines[0], lines[2])), sessionId).Errors);
        var badNumber = lines[1].Split(',');
        badNumber[^1] = "not-a-number";
        Assert.NotEmpty(FlightFileFormat.ReadCsv(new StringReader(string.Join('\n', lines[0], string.Join(',', badNumber))), sessionId).Errors);
    }

    [Fact]
    public void Randomly_damaged_flight_files_never_throw()
    {
        var (native, csv, sessionId) = ValidFlightFiles();
        foreach (var damaged in Mutate(native, seed: 7002))
        {
            var (_, records, errors) = FlightFileFormat.ReadNative(new StringReader(damaged));
            if (errors.Count == 0)
            {
                Assert.Equal(3, records.Count);
            }
        }

        foreach (var damaged in Mutate(csv, seed: 7003))
        {
            _ = FlightFileFormat.ReadCsv(new StringReader(damaged), sessionId);
        }
    }

    // ---------- Map files (GeoJSON) ----------

    private const string ValidGeoJson = """
        { "type": "FeatureCollection", "features": [
          { "type": "Feature", "properties": { "name": "Field" }, "geometry": { "type": "Polygon",
            "coordinates": [ [ [77.2, 28.6], [77.21, 28.6], [77.21, 28.61], [77.2, 28.61], [77.2, 28.6] ] ] } }
        ] }
        """;

    [Fact]
    public async Task A_valid_map_file_imports()
    {
        var result = await Inspector().InspectAsync(Write("ok.geojson", ValidGeoJson), CancellationToken.None);
        Assert.True(result.CanImport, string.Join("; ", result.Errors));
    }

    [Theory]
    [InlineData("empty.geojson", "")]
    [InlineData("bom-only.geojson", "﻿")]
    [InlineData("text.geojson", "hello")]
    [InlineData("type.geojson", "{\"type\":\"Spreadsheet\"}")]
    [InlineData("strings.geojson", "{\"type\":\"Point\",\"coordinates\":[\"a\",\"b\"]}")]
    [InlineData("range.geojson", "{\"type\":\"Point\",\"coordinates\":[200,95]}")]
    [InlineData("no-features.geojson", "{\"type\":\"FeatureCollection\",\"features\":[]}")]
    [InlineData("bowtie.geojson", "{\"type\":\"Polygon\",\"coordinates\":[[[0,0],[1,1],[1,0],[0,1],[0,0]]]}")]
    [InlineData("open-ring.geojson", "{\"type\":\"Polygon\",\"coordinates\":[[[0,0],[1,0],[1,1],[0,1]]]}")]
    [InlineData("shapefile.zip", "PK\u0003\u0004rest of a zip file")]
    [InlineData("deep.geojson", "")]
    public async Task Broken_map_files_are_refused_with_reasons(string name, string content)
    {
        if (name == "deep.geojson")
        {
            content = "{\"type\":\"Point\",\"coordinates\":" + new string('[', 50_000) + new string(']', 50_000) + "}";
        }

        var result = await Inspector().InspectAsync(Write(name, content), CancellationToken.None);
        Assert.False(result.CanImport);
        Assert.NotEmpty(result.Errors);
    }

    [Fact]
    public async Task Missing_and_oversized_map_files_are_refused()
    {
        Assert.False((await Inspector().InspectAsync(Path.Combine(_dir, "missing.geojson"), CancellationToken.None)).CanImport);
        Assert.False((await Inspector().InspectAsync(Path.Combine(_dir, "no-such-folder", "x.geojson"), CancellationToken.None)).CanImport);

        var settings = new AppSettings();
        settings.Gis.MaxImportMegabytes = 1;
        var big = Write("big.geojson", ValidGeoJson + new string(' ', 1024 * 1024 + 1));
        var result = await new GeoJsonFileInspector(Options.Create(settings)).InspectAsync(big, CancellationToken.None);
        Assert.Contains(result.Errors, e => e.Contains("MB", StringComparison.Ordinal));
    }

    [Fact]
    public async Task Randomly_damaged_map_files_never_throw()
    {
        var inspector = Inspector();
        var i = 0;
        foreach (var damaged in Mutate(ValidGeoJson, seed: 7004))
        {
            var result = await inspector.InspectAsync(Write($"m{i++}.geojson", damaged), CancellationToken.None);
            Assert.True(result.CanImport || result.Errors.Count > 0);
        }
    }

    public void Dispose() => Directory.Delete(_dir, recursive: true);

    /// <summary>
    /// Seeded damage of the kinds real files suffer: truncation, flipped bytes, deleted and
    /// duplicated spans, and stray characters that matter to JSON and CSV.
    /// </summary>
    internal static IEnumerable<string> Mutate(string valid, int seed)
    {
        var random = new Random(seed);
        string[] tokens = ["\"", "{", "}", "[", "]", ",", ":", "-", "1e309", "NaN", "null", "\n", "\0", "﻿", "�"];
        for (var n = 0; n < Mutations; n++)
        {
            var text = new StringBuilder(valid);
            var edits = 1 + random.Next(4);
            for (var e = 0; e < edits && text.Length > 0; e++)
            {
                var at = random.Next(text.Length);
                switch (random.Next(5))
                {
                    case 0:
                        text.Length = at;
                        break;
                    case 1:
                        text[at] = (char)random.Next(1, 0x2FF);
                        break;
                    case 2:
                        text.Remove(at, Math.Min(random.Next(1, 20), text.Length - at));
                        break;
                    case 3:
                        var len = Math.Min(random.Next(1, 40), text.Length - at);
                        text.Insert(at, text.ToString(at, len));
                        break;
                    default:
                        text.Insert(at, tokens[random.Next(tokens.Length)]);
                        break;
                }
            }

            yield return text.ToString();
        }
    }

    private static GeoJsonFileInspector Inspector() => new(Options.Create(new AppSettings()));

    private string Write(string name, string content)
    {
        var path = Path.Combine(_dir, name);
        File.WriteAllText(path, content, new UTF8Encoding(false));
        return path;
    }

    private static (string Native, string Csv, Guid SessionId) ValidFlightFiles()
    {
        var sessionId = Guid.NewGuid();
        var t0 = new DateTimeOffset(2026, 12, 10, 9, 0, 0, TimeSpan.Zero);
        var records = Enumerable.Range(0, 3).Select(i => new FlightRecord(sessionId, i, new TelemetrySample
        {
            ProtocolId = "trigun-sim/1",
            SourceId = "1",
            ReceivedAtUtc = t0.AddSeconds(i),
            Latitude = 28.6 + (i * 0.001),
            Longitude = 77.2,
            AltitudeRelativeMeters = 40 + i,
            BatteryRemainingPercent = 80,
        })).ToList();

        var header = new FlightFileHeader
        {
            SessionId = sessionId,
            VehicleId = Guid.NewGuid(),
            Source = "Simulator",
            Status = "Completed",
            StartedAtUtc = t0,
            EndedAtUtc = t0.AddSeconds(3),
            RecordCount = records.Count,
            DroppedRecordCount = 0,
            ExportedAtUtc = t0.AddMinutes(1),
        };

        var native = string.Join('\n', new[] { FlightFileFormat.NativeHeaderLine(header) }.Concat(records.Select(FlightFileFormat.NativeRecordLine))) + "\n";
        var csv = FlightFileFormat.CsvHeader + "\n" + string.Join('\n', records.Select(FlightFileFormat.CsvLine)) + "\n";
        return (native, csv, sessionId);
    }
}

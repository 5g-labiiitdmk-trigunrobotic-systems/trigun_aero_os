using System.Globalization;
using System.Text.Json;
using TrigunAeroOS.Application.Abstractions.Telemetry;
using TrigunAeroOS.Domain.Telemetry;
using TrigunAeroOS.Infrastructure.Telemetry.TrigunSim;

namespace TrigunAeroOS.Infrastructure.Tests.Telemetry;

/// <summary>Phase 4 acceptance: "parser fixtures pass".</summary>
public sealed class TrigunSimDecoderTests
{
    private static readonly DateTimeOffset Received = new(2026, 12, 4, 10, 0, 0, TimeSpan.Zero);
    private static readonly string FixtureDir = Path.Combine(AppContext.BaseDirectory, "Fixtures", "trigun-sim-v1");

    public static TheoryData<string> Fixtures()
    {
        var data = new TheoryData<string>();
        foreach (var file in Directory.GetFiles(FixtureDir, "*.hex").Order(StringComparer.Ordinal))
        {
            data.Add(Path.GetFileNameWithoutExtension(file));
        }

        return data;
    }

    [Fact]
    public void Fixture_set_is_present() => Assert.True(Fixtures().Count >= 15);

    [Theory]
    [MemberData(nameof(Fixtures))]
    public void Fixture_decodes_as_expected_whole(string name) => Check(name, chunkSize: int.MaxValue);

    [Theory]
    [MemberData(nameof(Fixtures))]
    public void Fixture_decodes_the_same_one_byte_at_a_time(string name) => Check(name, chunkSize: 1);

    [Fact]
    public void Garbage_is_always_consumed_so_the_reader_never_stalls()
    {
        var decoder = new TrigunSimDecoder();
        var garbage = new byte[decoder.MaxFrameLength * 4];
        new Random(42).NextBytes(garbage);
        garbage.AsSpan().Replace((byte)0xA5, (byte)0x00);
        var output = new List<DecodeEvent>();
        Assert.Equal(garbage.Length, decoder.Decode(garbage, Received, output));
        Assert.All(output, e => Assert.Equal(DecodeProblem.SkippedBytes, e.Problem));
    }

    [Fact]
    public void Random_bytes_never_throw()
    {
        var decoder = new TrigunSimDecoder();
        var random = new Random(7);
        for (var i = 0; i < 2_000; i++)
        {
            var bytes = new byte[random.Next(0, 300)];
            random.NextBytes(bytes);
            if (bytes.Length > 1 && i % 2 == 0)
            {
                bytes[0] = TrigunSimProtocol.Sync1;
                bytes[1] = TrigunSimProtocol.Sync2;
            }

            var consumed = decoder.Decode(bytes, Received, new List<DecodeEvent>());
            Assert.InRange(consumed, 0, bytes.Length);
            if (bytes.Length >= decoder.MaxFrameLength)
            {
                Assert.True(consumed > 0);
            }
        }
    }

    [Fact]
    public void Missing_values_are_null_never_zero()
    {
        var events = Decode(Read("missing_values"), int.MaxValue);
        var motion = events[0].Sample!;
        Assert.Null(motion.GroundSpeedMetersPerSecond);
        Assert.Null(motion.HeadingDegrees);
        Assert.Null(motion.RollDegrees);
        Assert.Null(motion.PitchDegrees);
        Assert.Empty(motion.PresentFields());
        Assert.Null(events[1].Sample!.BatteryVoltage);
        Assert.Null(events[1].Sample!.BatteryRemainingPercent);
    }

    private static void Check(string name, int chunkSize)
    {
        using var expected = JsonDocument.Parse(File.ReadAllText(Path.Combine(FixtureDir, name + ".expected.json")));
        var events = Decode(Read(name), chunkSize);
        var rows = expected.RootElement.EnumerateArray().ToList();
        if (chunkSize == 1)
        {
            // Split input can split a run of noise into several runs; compare with runs collapsed.
            events = [.. events.Where((e, i) => !(e.Problem == DecodeProblem.SkippedBytes && i > 0 && events[i - 1].Problem == DecodeProblem.SkippedBytes))];
            rows = [.. rows.Where((r, i) => !(IsSkip(r) && i > 0 && IsSkip(rows[i - 1])))];
        }

        Assert.Equal(rows.Count, events.Count);

        for (var i = 0; i < rows.Count; i++)
        {
            var row = rows[i];
            var e = events[i];
            if (row.GetProperty("kind").GetString() == "problem")
            {
                Assert.Null(e.Sample);
                Assert.Equal(Enum.Parse<DecodeProblem>(row.GetProperty("problem").GetString()!), e.Problem);
                continue;
            }

            var s = Assert.IsType<TelemetrySample>(e.Sample);
            Assert.Equal("trigun-sim/1", s.ProtocolId);
            Assert.Equal(Received, s.ReceivedAtUtc);
            Assert.Equal(row.GetProperty("sequence").GetInt32(), s.Sequence);
            Expect(row, "sourceId", v => Assert.Equal(v.GetString(), s.SourceId));
            Expect(row, "heartbeat", v => Assert.Equal(v.GetBoolean(), s.IsHeartbeat));
            Expect(row, "sourceTimeMs", v => Assert.Equal(DateTimeOffset.FromUnixTimeMilliseconds(v.GetInt64()), s.SourceTimestampUtc));
            Near(row, "latitude", s.Latitude);
            Near(row, "longitude", s.Longitude);
            Near(row, "altitudeMsl", s.AltitudeMslMeters);
            Near(row, "altitudeRelative", s.AltitudeRelativeMeters);
            Near(row, "groundSpeed", s.GroundSpeedMetersPerSecond);
            Near(row, "heading", s.HeadingDegrees);
            Near(row, "roll", s.RollDegrees);
            Near(row, "pitch", s.PitchDegrees);
            Near(row, "batteryVoltage", s.BatteryVoltage);
            Near(row, "batteryRemaining", s.BatteryRemainingPercent);
            Expect(row, "allMissing", _ => Assert.Empty(s.PresentFields()));
            Expect(row, "invalid", v =>
            {
                var check = TelemetrySampleValidator.Check(s, TimeSpan.FromDays(3650), TimeSpan.FromDays(3650));
                Assert.Equal(v.EnumerateArray().Select(x => Enum.Parse<TelemetryField>(x.GetString()!)).ToHashSet(), check.InvalidFields.Keys.ToHashSet());
            });
        }
    }

    private static bool IsSkip(JsonElement row) => row.TryGetProperty("problem", out var p) && p.GetString() == "SkippedBytes";

    private static List<DecodeEvent> Decode(byte[] bytes, int chunkSize)
    {
        var decoder = new TrigunSimDecoder();
        var buffer = new List<byte>();
        var events = new List<DecodeEvent>();
        for (var offset = 0; offset < bytes.Length; offset += chunkSize)
        {
            buffer.AddRange(bytes.Skip(offset).Take(chunkSize));
            var consumed = decoder.Decode(buffer.ToArray(), Received, events);
            buffer.RemoveRange(0, consumed);
        }

        return events;
    }

    private static byte[] Read(string name) =>
        File.ReadAllText(Path.Combine(FixtureDir, name + ".hex"))
            .Split((char[])[' ', '\n', '\r'], StringSplitOptions.RemoveEmptyEntries)
            .Select(h => byte.Parse(h, NumberStyles.HexNumber, CultureInfo.InvariantCulture))
            .ToArray();

    private static void Expect(JsonElement row, string property, Action<JsonElement> check)
    {
        if (row.TryGetProperty(property, out var value))
        {
            check(value);
        }
    }

    private static void Near(JsonElement row, string property, double? actual) =>
        Expect(row, property, v =>
        {
            Assert.NotNull(actual);
            Assert.Equal(v.GetDouble(), actual.Value, 6);
        });
}

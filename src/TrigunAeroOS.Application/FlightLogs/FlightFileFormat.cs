using System.Globalization;
using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;
using TrigunAeroOS.Domain.FlightSessions;
using TrigunAeroOS.Domain.Telemetry;

namespace TrigunAeroOS.Application.FlightLogs;

public enum FlightExportFormat
{
    /// <summary>docs/formats/flight-csv-v1.md</summary>
    Csv,

    /// <summary>docs/formats/trigun-flight-v1.md (JSON Lines)</summary>
    Native,
}

/// <summary>First line of a native export.</summary>
public sealed record FlightFileHeader
{
    public const string FormatName = "trigun-flight";
    public const int Version = 1;

    public string Format { get; init; } = FormatName;

    public int FormatVersion { get; init; } = Version;

    public required Guid SessionId { get; init; }

    public required Guid VehicleId { get; init; }

    public required string Source { get; init; }

    public required string Status { get; init; }

    public required DateTimeOffset StartedAtUtc { get; init; }

    public DateTimeOffset? EndedAtUtc { get; init; }

    public required long RecordCount { get; init; }

    public required long DroppedRecordCount { get; init; }

    public string? EndReason { get; init; }

    public required DateTimeOffset ExportedAtUtc { get; init; }
}

/// <summary>
/// Writers and readers for flight exports (LOG-006). Both formats carry the same values, written
/// so they read back identically (round trip). Readers are strict: unknown fields, missing
/// fields, out-of-order indexes and a wrong record count are all errors.
/// </summary>
public static class FlightFileFormat
{
    public const string CsvHeader = "index,received_at_utc,source_timestamp_utc,source_sequence,protocol_id,source_id,is_heartbeat,latitude,longitude,altitude_msl_m,altitude_rel_m,ground_speed_mps,heading_deg,roll_deg,pitch_deg,battery_v,battery_pct,rejected_fields";

    private const string TimeFormat = "yyyy-MM-dd'T'HH:mm:ss.fffffff'Z'";

    private static readonly JsonSerializerOptions Json = new()
    {
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        UnmappedMemberHandling = JsonUnmappedMemberHandling.Disallow,
        DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull,
        NumberHandling = JsonNumberHandling.Strict,
        MaxDepth = 8,
        Converters = { new JsonStringEnumConverter() },
    };

    public static string FileExtension(FlightExportFormat format) => format == FlightExportFormat.Csv ? ".csv" : ".trigun-flight.jsonl";

    public static string NativeHeaderLine(FlightFileHeader header) => JsonSerializer.Serialize(header, Json);

    public static string NativeRecordLine(FlightRecord record)
    {
        ArgumentNullException.ThrowIfNull(record);
        var s = record.Sample;
        return JsonSerializer.Serialize(
            new RecordLine
            {
                Index = record.Index,
                ReceivedAtUtc = s.ReceivedAtUtc,
                SourceTimestampUtc = s.SourceTimestampUtc,
                Sequence = s.Sequence,
                ProtocolId = s.ProtocolId,
                SourceId = s.SourceId,
                Heartbeat = s.IsHeartbeat,
                Latitude = s.Latitude,
                Longitude = s.Longitude,
                AltitudeMslMeters = s.AltitudeMslMeters,
                AltitudeRelativeMeters = s.AltitudeRelativeMeters,
                GroundSpeedMetersPerSecond = s.GroundSpeedMetersPerSecond,
                HeadingDegrees = s.HeadingDegrees,
                RollDegrees = s.RollDegrees,
                PitchDegrees = s.PitchDegrees,
                BatteryVoltage = s.BatteryVoltage,
                BatteryRemainingPercent = s.BatteryRemainingPercent,
                RejectedFields = s.RejectedFields.Count == 0 ? null : [.. s.RejectedFields],
            },
            Json);
    }

    public static string CsvLine(FlightRecord record)
    {
        ArgumentNullException.ThrowIfNull(record);
        var s = record.Sample;
        return string.Join(',',
            record.Index.ToString(CultureInfo.InvariantCulture),
            Time(s.ReceivedAtUtc),
            s.SourceTimestampUtc is { } t ? Time(t) : string.Empty,
            s.Sequence?.ToString(CultureInfo.InvariantCulture) ?? string.Empty,
            Text(s.ProtocolId),
            Text(s.SourceId),
            s.IsHeartbeat ? "1" : "0",
            Num(s.Latitude),
            Num(s.Longitude),
            Num(s.AltitudeMslMeters),
            Num(s.AltitudeRelativeMeters),
            Num(s.GroundSpeedMetersPerSecond),
            Num(s.HeadingDegrees),
            Num(s.RollDegrees),
            Num(s.PitchDegrees),
            Num(s.BatteryVoltage),
            Num(s.BatteryRemainingPercent),
            string.Join(';', s.RejectedFields));
    }

    /// <summary>Reads a native export. Returns the header and records, or the problems found.</summary>
    public static (FlightFileHeader? Header, IReadOnlyList<FlightRecord> Records, IReadOnlyList<string> Errors) ReadNative(TextReader reader)
    {
        ArgumentNullException.ThrowIfNull(reader);
        var errors = new List<string>();
        var records = new List<FlightRecord>();
        FlightFileHeader? header;
        try
        {
            header = JsonSerializer.Deserialize<FlightFileHeader>(reader.ReadLine() ?? string.Empty, Json);
        }
        catch (JsonException ex)
        {
            return (null, [], [$"Line 1 is not a valid header: {ex.Message}"]);
        }

        if (header is null || header.Format != FlightFileHeader.FormatName || header.FormatVersion != FlightFileHeader.Version)
        {
            return (null, [], [$"Not a {FlightFileHeader.FormatName} version {FlightFileHeader.Version} file."]);
        }

        var lineNumber = 1;
        while (reader.ReadLine() is { } line)
        {
            lineNumber++;
            if (line.Length == 0)
            {
                continue;
            }

            try
            {
                var r = JsonSerializer.Deserialize<RecordLine>(line, Json) ?? throw new JsonException("empty record");
                if (r.Index != records.Count)
                {
                    errors.Add($"Line {lineNumber}: expected record {records.Count}, found {r.Index}.");
                    break;
                }

                records.Add(new FlightRecord(header.SessionId, r.Index, new TelemetrySample
                {
                    ProtocolId = r.ProtocolId ?? throw new JsonException("protocolId is required"),
                    ReceivedAtUtc = r.ReceivedAtUtc ?? throw new JsonException("receivedAtUtc is required"),
                    SourceTimestampUtc = r.SourceTimestampUtc,
                    Sequence = r.Sequence,
                    SourceId = r.SourceId,
                    IsHeartbeat = r.Heartbeat,
                    Latitude = r.Latitude,
                    Longitude = r.Longitude,
                    AltitudeMslMeters = r.AltitudeMslMeters,
                    AltitudeRelativeMeters = r.AltitudeRelativeMeters,
                    GroundSpeedMetersPerSecond = r.GroundSpeedMetersPerSecond,
                    HeadingDegrees = r.HeadingDegrees,
                    RollDegrees = r.RollDegrees,
                    PitchDegrees = r.PitchDegrees,
                    BatteryVoltage = r.BatteryVoltage,
                    BatteryRemainingPercent = r.BatteryRemainingPercent,
                    RejectedFields = r.RejectedFields ?? [],
                }));
            }
            catch (JsonException ex)
            {
                errors.Add($"Line {lineNumber}: {ex.Message}");
                break;
            }
        }

        if (errors.Count == 0 && records.Count != header.RecordCount)
        {
            errors.Add($"The header says {header.RecordCount} records but the file has {records.Count}.");
        }

        return (header, records, errors);
    }

    /// <summary>Reads a CSV export back into records, checking the header and every value.</summary>
    public static (IReadOnlyList<FlightRecord> Records, IReadOnlyList<string> Errors) ReadCsv(TextReader reader, Guid sessionId)
    {
        ArgumentNullException.ThrowIfNull(reader);
        if (reader.ReadLine() != CsvHeader)
        {
            return ([], ["The first line is not the expected CSV header."]);
        }

        var records = new List<FlightRecord>();
        var lineNumber = 1;
        while (reader.ReadLine() is { } line)
        {
            lineNumber++;
            var f = SplitCsv(line);
            if (f is null || f.Count != 18)
            {
                return (records, [$"Line {lineNumber}: expected 18 columns."]);
            }

            try
            {
                var index = long.Parse(f[0], NumberStyles.None, CultureInfo.InvariantCulture);
                if (index != records.Count)
                {
                    return (records, [$"Line {lineNumber}: expected record {records.Count}, found {index}."]);
                }

                records.Add(new FlightRecord(sessionId, index, new TelemetrySample
                {
                    ReceivedAtUtc = ParseTime(f[1]),
                    SourceTimestampUtc = f[2].Length == 0 ? null : ParseTime(f[2]),
                    Sequence = f[3].Length == 0 ? null : int.Parse(f[3], NumberStyles.AllowLeadingSign, CultureInfo.InvariantCulture),
                    ProtocolId = Untext(f[4]) ?? throw new FormatException("protocol_id is required"),
                    SourceId = Untext(f[5]),
                    IsHeartbeat = f[6] switch { "1" => true, "0" => false, _ => throw new FormatException("is_heartbeat must be 0 or 1") },
                    Latitude = ParseNum(f[7]),
                    Longitude = ParseNum(f[8]),
                    AltitudeMslMeters = ParseNum(f[9]),
                    AltitudeRelativeMeters = ParseNum(f[10]),
                    GroundSpeedMetersPerSecond = ParseNum(f[11]),
                    HeadingDegrees = ParseNum(f[12]),
                    RollDegrees = ParseNum(f[13]),
                    PitchDegrees = ParseNum(f[14]),
                    BatteryVoltage = ParseNum(f[15]),
                    BatteryRemainingPercent = ParseNum(f[16]),
                    RejectedFields = f[17].Length == 0 ? [] : [.. f[17].Split(';').Select(x => Enum.TryParse<TelemetryField>(x, false, out var v) && Enum.IsDefined(v) ? v : throw new FormatException("unknown rejected field"))],
                }));
            }
            catch (Exception ex) when (ex is FormatException or OverflowException)
            {
                return (records, [$"Line {lineNumber}: {ex.Message}"]);
            }
        }

        return (records, []);
    }

    private static string Time(DateTimeOffset t) => t.UtcDateTime.ToString(TimeFormat, CultureInfo.InvariantCulture);

    private static DateTimeOffset ParseTime(string text) =>
        DateTimeOffset.ParseExact(text, TimeFormat, CultureInfo.InvariantCulture, DateTimeStyles.AssumeUniversal | DateTimeStyles.AdjustToUniversal);

    private static string Num(double? v) => v?.ToString("R", CultureInfo.InvariantCulture) ?? string.Empty;

    private static double? ParseNum(string text) =>
        text.Length == 0 ? null : double.Parse(text, NumberStyles.Float, CultureInfo.InvariantCulture);

    /// <summary>
    /// Quotes text when needed, and prefixes a quote mark when it starts like a spreadsheet formula
    /// (=, +, -, @, tab or carriage return), so opening the file cannot run anything (CSV injection).
    /// </summary>
    private static string Text(string? value)
    {
        if (string.IsNullOrEmpty(value))
        {
            return string.Empty;
        }

        if (value[0] is '=' or '+' or '-' or '@' or '\t' or '\r' or '\'')
        {
            value = "'" + value;
        }

        return value.IndexOfAny([',', '"', '\n', '\r']) >= 0 ? "\"" + value.Replace("\"", "\"\"", StringComparison.Ordinal) + "\"" : value;
    }

    private static string? Untext(string value)
    {
        if (value.Length == 0)
        {
            return null;
        }

        return value[0] == '\'' ? value[1..] : value;
    }

    private static List<string>? SplitCsv(string line)
    {
        var fields = new List<string>();
        var current = new StringBuilder();
        var quoted = false;
        for (var i = 0; i < line.Length; i++)
        {
            var c = line[i];
            if (quoted)
            {
                if (c == '"' && i + 1 < line.Length && line[i + 1] == '"')
                {
                    current.Append('"');
                    i++;
                }
                else if (c == '"')
                {
                    quoted = false;
                }
                else
                {
                    current.Append(c);
                }
            }
            else if (c == '"' && current.Length == 0)
            {
                quoted = true;
            }
            else if (c == ',')
            {
                fields.Add(current.ToString());
                current.Clear();
            }
            else
            {
                current.Append(c);
            }
        }

        if (quoted)
        {
            return null;
        }

        fields.Add(current.ToString());
        return fields;
    }

    private sealed class RecordLine
    {
        public long Index { get; set; }

        public DateTimeOffset? ReceivedAtUtc { get; set; }

        public DateTimeOffset? SourceTimestampUtc { get; set; }

        public int? Sequence { get; set; }

        public string? ProtocolId { get; set; }

        public string? SourceId { get; set; }

        public bool Heartbeat { get; set; }

        public double? Latitude { get; set; }

        public double? Longitude { get; set; }

        public double? AltitudeMslMeters { get; set; }

        public double? AltitudeRelativeMeters { get; set; }

        public double? GroundSpeedMetersPerSecond { get; set; }

        public double? HeadingDegrees { get; set; }

        public double? RollDegrees { get; set; }

        public double? PitchDegrees { get; set; }

        public double? BatteryVoltage { get; set; }

        public double? BatteryRemainingPercent { get; set; }

        public TelemetryField[]? RejectedFields { get; set; }
    }
}

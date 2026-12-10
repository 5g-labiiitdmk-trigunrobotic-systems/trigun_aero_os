using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;
using TrigunAeroOS.Contracts.Missions;
using TrigunAeroOS.Domain.Common;
using TrigunAeroOS.Domain.Missions;

namespace TrigunAeroOS.Application.Missions;

/// <summary>A mission file that was read and checked, ready to become a mission.</summary>
public sealed record ParsedMission(string Name, IReadOnlyList<Waypoint> Waypoints);

/// <summary>
/// Reads and writes the native mission file (MIS-006, docs/formats/mission-v1.md). Reading is
/// strict: size limit, unknown properties rejected, sequence numbers unique and contiguous,
/// every value range-checked. Errors are collected so the user sees all of them at once.
/// </summary>
public static class MissionFileFormat
{
    public const int MaxFileBytes = 5 * 1024 * 1024;
    public const string FileExtension = ".trigun-mission.json";

    private static readonly JsonSerializerOptions Options = new()
    {
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        UnmappedMemberHandling = JsonUnmappedMemberHandling.Disallow,
        DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull,
        MaxDepth = 16,
        WriteIndented = true,
        NumberHandling = JsonNumberHandling.Strict,
        AllowTrailingCommas = false,
        ReadCommentHandling = JsonCommentHandling.Disallow,
    };

    public static string Write(Mission mission, string? vehicleName, DateTimeOffset exportedAtUtc)
    {
        ArgumentNullException.ThrowIfNull(mission);
        var document = new MissionDocumentV1
        {
            Name = mission.Name,
            VehicleName = vehicleName,
            ExportedAtUtc = exportedAtUtc,
            Waypoints = [.. mission.Waypoints.Select((w, i) => new WaypointDocumentV1
            {
                Sequence = i,
                Latitude = w.Coordinate.Latitude,
                Longitude = w.Coordinate.Longitude,
                AltitudeMeters = w.AltitudeMeters,
                AltitudeReference = w.AltitudeMeters is null ? null : w.AltitudeReference.ToString(),
                SpeedMetersPerSecond = w.SpeedMetersPerSecond,
            })],
        };
        return JsonSerializer.Serialize(document, Options);
    }

    /// <summary>Parses a file's text. Returns the mission, or the list of everything wrong with it.</summary>
    public static (ParsedMission? Mission, IReadOnlyList<string> Errors) Read(string json)
    {
        ArgumentNullException.ThrowIfNull(json);
        if (string.IsNullOrWhiteSpace(json))
        {
            return (null, ["The file is empty."]);
        }

        if (Encoding.UTF8.GetByteCount(json) > MaxFileBytes)
        {
            return (null, [$"The file is larger than {MaxFileBytes / (1024 * 1024)} MB."]);
        }

        MissionDocumentV1? document;
        try
        {
            document = JsonSerializer.Deserialize<MissionDocumentV1>(json, Options);
        }
        catch (JsonException ex)
        {
            // JsonException messages name the path and position, never file contents beyond that.
            return (null, [$"The file is not a valid mission file: {ex.Message}"]);
        }

        if (document is null)
        {
            return (null, ["The file is empty."]);
        }

        var errors = new List<string>();
        if (!string.Equals(document.Format, MissionDocumentV1.FormatName, StringComparison.Ordinal))
        {
            errors.Add($"The file is not a {MissionDocumentV1.FormatName} file.");
        }

        if (document.FormatVersion != MissionDocumentV1.Version)
        {
            errors.Add($"Format version {document.FormatVersion} is not supported; this build reads version {MissionDocumentV1.Version}.");
        }

        if (string.IsNullOrWhiteSpace(document.Name) || document.Name.Trim().Length > Mission.MaxNameLength)
        {
            errors.Add($"The mission name is missing or longer than {Mission.MaxNameLength} characters.");
        }

        var points = document.Waypoints ?? [];
        if (points.Count > Mission.MaxWaypoints)
        {
            errors.Add($"The file has more than {Mission.MaxWaypoints} waypoints.");
            return (null, errors);
        }

        var seen = new HashSet<int>();
        foreach (var p in points)
        {
            if (p is null)
            {
                errors.Add("A waypoint entry is empty.");
                continue;
            }

            if (!seen.Add(p.Sequence))
            {
                errors.Add($"Waypoint sequence {p.Sequence} appears more than once.");
            }
        }

        if (errors.Count == 0 && !seen.SetEquals(Enumerable.Range(0, points.Count)))
        {
            errors.Add("Waypoint sequence numbers must run 0, 1, 2 … without gaps.");
        }

        var waypoints = new List<Waypoint>();
        foreach (var p in points.Where(p => p is not null).OrderBy(p => p.Sequence))
        {
            try
            {
                var reference = AltitudeReference.None;
                if (p.AltitudeReference is { } text && (!Enum.TryParse(text, ignoreCase: false, out reference) || !Enum.IsDefined(reference) || reference == AltitudeReference.None))
                {
                    errors.Add($"Waypoint {p.Sequence}: unknown altitude reference.");
                    continue;
                }

                waypoints.Add(new Waypoint(new GeoCoordinate(p.Latitude, p.Longitude), p.AltitudeMeters, reference, p.SpeedMetersPerSecond));
            }
            catch (DomainValidationException ex)
            {
                errors.Add($"Waypoint {p.Sequence}: {ex.Message}");
            }
        }

        return errors.Count > 0 ? (null, errors) : (new ParsedMission(document.Name.Trim(), waypoints), []);
    }
}

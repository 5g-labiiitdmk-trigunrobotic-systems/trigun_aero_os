using System.Globalization;
using System.Security.Cryptography;
using System.Text;

namespace TrigunAeroOS.Domain.Missions.Validation;

public enum IssueSeverity
{
    Warning,
    Error,
}

/// <summary>Which validation layer found the issue (blueprint 7.4).</summary>
public enum ValidationLayer
{
    Syntax,
    Coordinate,
    Geometry,
    VehicleProfile,
    Policy,
    Completeness,
    Export,
}

/// <summary>One finding. <see cref="Code"/> is stable for tests and filters; <see cref="Message"/> is for people.</summary>
public sealed record ValidationIssue(string Code, IssueSeverity Severity, ValidationLayer Layer, string Message, int? WaypointIndex = null);

/// <summary>Structured result (blueprint 7.4): never just a Boolean.</summary>
public sealed record MissionValidationResult(
    Guid MissionId,
    string ContentHash,
    string RuleSetVersion,
    DateTimeOffset CheckedAtUtc,
    IReadOnlyList<ValidationIssue> Issues)
{
    public bool IsValid => Errors.Count == 0;

    public IReadOnlyList<ValidationIssue> Errors => [.. Issues.Where(i => i.Severity == IssueSeverity.Error)];

    public IReadOnlyList<ValidationIssue> Warnings => [.. Issues.Where(i => i.Severity == IssueSeverity.Warning)];
}

/// <summary>
/// A stable fingerprint of everything validation looks at: vehicle, waypoints and the vehicle's
/// limits. If any of them change after validation, the fingerprint changes and the mission is
/// no longer ready (MIS-008). The name is left out on purpose: renaming changes nothing checked.
/// </summary>
public static class MissionFingerprint
{
    public static string Compute(Mission mission, Vehicles.VehicleProfile? vehicle) => Compute(mission, vehicle, []);

    /// <summary>Includes each geofence's id and version, so editing a geofence withdraws readiness.</summary>
    public static string Compute(Mission mission, Vehicles.VehicleProfile? vehicle, IEnumerable<Geofences.Geofence> geofences)
    {
        ArgumentNullException.ThrowIfNull(geofences);
        ArgumentNullException.ThrowIfNull(mission);
        var text = new StringBuilder();
        text.Append("v1|").Append(mission.Id.ToString("D")).Append('|').Append(mission.VehicleId?.ToString("D") ?? "-").Append('|');
        foreach (var w in mission.Waypoints)
        {
            text.Append(CultureInfo.InvariantCulture, $"{w.Coordinate.Latitude:R},{w.Coordinate.Longitude:R},{Num(w.AltitudeMeters)},{w.AltitudeReference},{Num(w.SpeedMetersPerSecond)};");
        }

        if (vehicle is not null)
        {
            var l = vehicle.Limits;
            text.Append(CultureInfo.InvariantCulture, $"|limits:{Num(l.MaxAltitudeMeters)},{l.MaxAltitudeReference},{Num(l.MaxSpeedMetersPerSecond)},{l.MaxWaypoints?.ToString(CultureInfo.InvariantCulture) ?? "-"},{string.Join('+', l.SupportedAltitudeReferences)}");
        }

        foreach (var g in geofences.OrderBy(g => g.Id))
        {
            text.Append(CultureInfo.InvariantCulture, $"|geofence:{g.Id:D}@{g.Version}");
        }

        return Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(text.ToString())));
    }

    private static string Num(double? value) => value?.ToString("R", CultureInfo.InvariantCulture) ?? "-";
}

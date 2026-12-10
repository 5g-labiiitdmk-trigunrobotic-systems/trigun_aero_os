using TrigunAeroOS.Domain.Vehicles;

namespace TrigunAeroOS.Domain.Missions.Validation;

/// <summary>
/// Layered mission validation (blueprint 7.4, MIS-004, MIS-005). It only applies limits that
/// are documented in the vehicle profile; it never invents altitude, speed or separation limits.
/// When a check cannot run because nothing is documented, it says so as a warning instead of
/// passing silently.
/// </summary>
public static class MissionValidator
{
    /// <summary>Bump when rules change, so earlier "ready" results stop counting. Version 2 adds geofence checks (Phase 5).</summary>
    public const string RuleSetVersion = "trigun-mission-rules/2";

    public static MissionValidationResult Validate(Mission mission, VehicleProfile? vehicle, DateTimeOffset nowUtc) =>
        Validate(mission, vehicle, nowUtc, []);

    /// <summary>
    /// Validates with the mission's geofences included in the fingerprint. Geofence geometry checks
    /// need a geometry library, so the application layer adds those issues (see MissionService).
    /// </summary>
    public static MissionValidationResult Validate(Mission mission, VehicleProfile? vehicle, DateTimeOffset nowUtc, IReadOnlyCollection<Geofences.Geofence> geofences)
    {
        ArgumentNullException.ThrowIfNull(geofences);
        ArgumentNullException.ThrowIfNull(mission);
        if (vehicle is not null && vehicle.Id != mission.VehicleId)
        {
            throw new ArgumentException("The vehicle profile passed in is not the mission's vehicle.", nameof(vehicle));
        }

        var issues = new List<ValidationIssue>();

        // 1. Syntax: the domain model already guarantees types, so only the schema version is checked here.
        if (mission.SchemaVersion != Mission.CurrentSchemaVersion)
        {
            issues.Add(new("syntax.schema_version", IssueSeverity.Error, ValidationLayer.Syntax, "The mission uses an older data layout. Save it again to upgrade it."));
        }

        // 2. Coordinates: GeoCoordinate enforces legal ranges on construction; re-check defensively.
        for (var i = 0; i < mission.Waypoints.Count; i++)
        {
            var c = mission.Waypoints[i].Coordinate;
            if (!double.IsFinite(c.Latitude) || !double.IsFinite(c.Longitude) || Math.Abs(c.Latitude) > 90 || Math.Abs(c.Longitude) > 180)
            {
                issues.Add(new("coordinate.range", IssueSeverity.Error, ValidationLayer.Coordinate, "Coordinate is outside the legal range.", i));
            }
        }

        // 3. Geometry of the path.
        if (mission.Waypoints.Count == 0)
        {
            issues.Add(new("geometry.empty", IssueSeverity.Error, ValidationLayer.Geometry, "The mission has no waypoints."));
        }

        for (var i = 1; i < mission.Waypoints.Count; i++)
        {
            if (mission.Waypoints[i] == mission.Waypoints[i - 1])
            {
                issues.Add(new("geometry.repeated_point", IssueSeverity.Warning, ValidationLayer.Geometry, "This waypoint repeats the previous one exactly.", i));
            }
        }

        // 4. Vehicle profile.
        if (mission.VehicleId is null)
        {
            issues.Add(new("vehicle.not_assigned", IssueSeverity.Error, ValidationLayer.VehicleProfile, "Choose a vehicle profile. Missions are checked against the vehicle's documented limits."));
        }
        else if (vehicle is null)
        {
            issues.Add(new("vehicle.missing", IssueSeverity.Error, ValidationLayer.VehicleProfile, "The mission's vehicle profile no longer exists."));
        }
        else
        {
            CheckAgainstLimits(mission, vehicle.Limits, issues);
        }

        // 5. Policy: no operational policy has been approved by the owner yet (ADR-0006).
        issues.Add(new("policy.not_configured", IssueSeverity.Warning, ValidationLayer.Policy, "No approved operational policy is configured, so policy checks (airspace, separation, site rules) were not run."));

        // 6. Completeness.
        for (var i = 0; i < mission.Waypoints.Count; i++)
        {
            if (mission.Waypoints[i].AltitudeMeters is null)
            {
                issues.Add(new("completeness.altitude_missing", IssueSeverity.Warning, ValidationLayer.Completeness, "Waypoint has no altitude.", i));
            }
        }

        return new MissionValidationResult(mission.Id, MissionFingerprint.Compute(mission, vehicle, geofences), RuleSetVersion, nowUtc, issues);
    }

    private static void CheckAgainstLimits(Mission mission, VehicleLimits limits, List<ValidationIssue> issues)
    {
        if (!limits.HasAnyLimit)
        {
            issues.Add(new("vehicle.no_documented_limits", IssueSeverity.Warning, ValidationLayer.VehicleProfile, "The vehicle profile has no documented limits, so altitude, speed and waypoint checks were not run."));
            return;
        }

        if (limits.MaxWaypoints is { } maxCount && mission.Waypoints.Count > maxCount)
        {
            issues.Add(new("vehicle.too_many_waypoints", IssueSeverity.Error, ValidationLayer.VehicleProfile, $"The vehicle accepts at most {maxCount} waypoints ({limits.Source})."));
        }

        for (var i = 0; i < mission.Waypoints.Count; i++)
        {
            var w = mission.Waypoints[i];
            if (w.AltitudeMeters is { } altitude)
            {
                if (limits.SupportedAltitudeReferences.Count > 0 && !limits.SupportedAltitudeReferences.Contains(w.AltitudeReference))
                {
                    issues.Add(new("vehicle.altitude_reference_unsupported", IssueSeverity.Error, ValidationLayer.VehicleProfile, $"The vehicle does not support altitude reference {w.AltitudeReference} ({limits.Source}).", i));
                }

                // Heights are only comparable when measured from the same reference.
                if (limits.MaxAltitudeMeters is { } maxAltitude)
                {
                    if (w.AltitudeReference != limits.MaxAltitudeReference)
                    {
                        issues.Add(new("vehicle.altitude_not_comparable", IssueSeverity.Warning, ValidationLayer.VehicleProfile, $"Altitude is {w.AltitudeReference} but the vehicle's maximum is documented {limits.MaxAltitudeReference}, so it was not compared.", i));
                    }
                    else if (altitude > maxAltitude)
                    {
                        issues.Add(new("vehicle.altitude_above_limit", IssueSeverity.Error, ValidationLayer.VehicleProfile, $"Altitude {altitude} m is above the documented maximum of {maxAltitude} m ({limits.Source}).", i));
                    }
                }
            }

            if (w.SpeedMetersPerSecond is { } speed && limits.MaxSpeedMetersPerSecond is { } maxSpeed && speed > maxSpeed)
            {
                issues.Add(new("vehicle.speed_above_limit", IssueSeverity.Error, ValidationLayer.VehicleProfile, $"Speed {speed} m/s is above the documented maximum of {maxSpeed} m/s ({limits.Source}).", i));
            }
        }
    }
}

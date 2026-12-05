using TrigunAeroOS.Domain.Common;
using TrigunAeroOS.Domain.Missions;
using TrigunAeroOS.Domain.Missions.Validation;
using TrigunAeroOS.Domain.Vehicles;
using static TrigunAeroOS.Domain.Tests.TestTime;

namespace TrigunAeroOS.Domain.Tests;

public sealed class MissionValidatorTests
{
    private static readonly VehicleLimits Documented = new(
        maxAltitudeMeters: 120,
        maxAltitudeReference: AltitudeReference.RelativeToHome,
        maxSpeedMetersPerSecond: 15,
        maxWaypoints: 3,
        supportedAltitudeReferences: [AltitudeReference.RelativeToHome, AltitudeReference.AboveMeanSeaLevel],
        source: "Airframe manual rev C, section 4");

    private static Waypoint Wp(double lat, double alt = 50, AltitudeReference reference = AltitudeReference.RelativeToHome, double? speed = 10) =>
        new(new GeoCoordinate(lat, 20), alt, reference, speed);

    private static (Mission Mission, VehicleProfile Vehicle) Setup(VehicleLimits? limits = null, params Waypoint[] waypoints)
    {
        var vehicle = VehicleProfile.Create(Guid.NewGuid(), "Quad 1", "multirotor", null, T0);
        vehicle.SetLimits(limits ?? Documented, T0);
        var mission = Mission.Create(Guid.NewGuid(), Guid.NewGuid(), "Survey", vehicle.Id, T0);
        foreach (var w in waypoints)
        {
            mission.AddWaypoint(w, T0);
        }

        return (mission, vehicle);
    }

    private static string[] Codes(MissionValidationResult r) => [.. r.Issues.Select(i => i.Code)];

    [Fact]
    public void A_mission_within_documented_limits_is_valid_but_still_warns_that_no_policy_ran()
    {
        var (m, v) = Setup(null, Wp(10.0), Wp(10.001));
        var result = MissionValidator.Validate(m, v, T0);

        Assert.True(result.IsValid);
        Assert.Empty(result.Errors);
        var warning = Assert.Single(result.Warnings);
        Assert.Equal("policy.not_configured", warning.Code);
        Assert.Equal(ValidationLayer.Policy, warning.Layer);
        Assert.Equal(MissionValidator.RuleSetVersion, result.RuleSetVersion);
    }

    [Fact]
    public void Empty_mission_without_vehicle_reports_each_problem_in_its_layer()
    {
        var m = Mission.Create(Guid.NewGuid(), Guid.NewGuid(), "Empty", null, T0);
        var result = MissionValidator.Validate(m, null, T0);

        Assert.False(result.IsValid);
        Assert.Contains(result.Errors, i => i is { Code: "geometry.empty", Layer: ValidationLayer.Geometry });
        Assert.Contains(result.Errors, i => i is { Code: "vehicle.not_assigned", Layer: ValidationLayer.VehicleProfile });
    }

    [Fact]
    public void Vehicle_that_no_longer_exists_is_an_error()
    {
        var m = Mission.Create(Guid.NewGuid(), Guid.NewGuid(), "Orphan", Guid.NewGuid(), T0);
        m.AddWaypoint(Wp(10), T0);
        Assert.Contains("vehicle.missing", Codes(MissionValidator.Validate(m, null, T0)));
    }

    [Fact]
    public void Passing_another_vehicle_is_a_programming_error() =>
        Assert.Throws<ArgumentException>(() =>
        {
            var (m, _) = Setup(null, Wp(10));
            var other = VehicleProfile.Create(Guid.NewGuid(), "Other", "multirotor", null, T0);
            MissionValidator.Validate(m, other, T0);
        });

    [Fact]
    public void Undocumented_limits_skip_checks_with_a_warning_instead_of_passing_silently()
    {
        var (m, v) = Setup(VehicleLimits.None, Wp(10, alt: 5_000, speed: 300));
        var result = MissionValidator.Validate(m, v, T0);

        Assert.True(result.IsValid);
        Assert.Contains(result.Warnings, i => i.Code == "vehicle.no_documented_limits");
    }

    [Fact]
    public void Altitude_and_speed_above_documented_limits_are_errors_on_the_right_waypoint()
    {
        var (m, v) = Setup(null, Wp(10), Wp(10.001, alt: 121), Wp(10.002, speed: 15.5));
        var result = MissionValidator.Validate(m, v, T0);

        Assert.False(result.IsValid);
        Assert.Contains(result.Errors, i => i is { Code: "vehicle.altitude_above_limit", WaypointIndex: 1 });
        Assert.Contains(result.Errors, i => i is { Code: "vehicle.speed_above_limit", WaypointIndex: 2 });
        Assert.All(result.Errors, i => Assert.Contains("Airframe manual rev C", i.Message, StringComparison.Ordinal));
    }

    [Fact]
    public void Altitudes_in_another_reference_are_not_compared_and_say_so()
    {
        var (m, v) = Setup(null, Wp(10, alt: 500, reference: AltitudeReference.AboveMeanSeaLevel));
        var result = MissionValidator.Validate(m, v, T0);

        Assert.True(result.IsValid);
        Assert.Contains(result.Warnings, i => i is { Code: "vehicle.altitude_not_comparable", WaypointIndex: 0 });
    }

    [Fact]
    public void Unsupported_altitude_reference_and_too_many_waypoints_are_errors()
    {
        var (m, v) = Setup(null, Wp(10), Wp(10.001), Wp(10.002), Wp(10.003, reference: AltitudeReference.AboveTerrain));
        var codes = Codes(MissionValidator.Validate(m, v, T0));

        Assert.Contains("vehicle.too_many_waypoints", codes);
        Assert.Contains("vehicle.altitude_reference_unsupported", codes);
    }

    [Fact]
    public void Repeated_points_and_missing_altitudes_are_warnings()
    {
        var bare = new Waypoint(new GeoCoordinate(10, 20));
        var (m, v) = Setup(new VehicleLimits(null, AltitudeReference.None, 15, null, null, "Manual"), bare, bare);
        var result = MissionValidator.Validate(m, v, T0);

        Assert.True(result.IsValid);
        Assert.Contains(result.Warnings, i => i is { Code: "geometry.repeated_point", WaypointIndex: 1 });
        Assert.Equal(2, result.Warnings.Count(i => i.Code == "completeness.altitude_missing"));
    }

    [Fact]
    public void Fingerprint_changes_when_waypoints_vehicle_or_limits_change_and_not_otherwise()
    {
        var (m, v) = Setup(null, Wp(10));
        var original = MissionFingerprint.Compute(m, v);

        Assert.Equal(original, MissionFingerprint.Compute(m, v));

        m.Rename("Renamed", T0.AddMinutes(1));
        Assert.Equal(original, MissionFingerprint.Compute(m, v));

        m.AddWaypoint(Wp(10.001), T0);
        var afterEdit = MissionFingerprint.Compute(m, v);
        Assert.NotEqual(original, afterEdit);

        v.SetLimits(new VehicleLimits(100, AltitudeReference.RelativeToHome, null, null, null, "Manual rev D"), T0);
        Assert.NotEqual(afterEdit, MissionFingerprint.Compute(m, v));
    }
}

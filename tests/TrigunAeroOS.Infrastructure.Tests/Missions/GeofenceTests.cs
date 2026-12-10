using TrigunAeroOS.Application.Abstractions.Persistence;
using TrigunAeroOS.Application.FlightLogs;
using TrigunAeroOS.Application.Missions;
using TrigunAeroOS.Application.Security;
using TrigunAeroOS.Application.Vehicles;
using TrigunAeroOS.Domain.Common;
using TrigunAeroOS.Domain.Geofences;
using TrigunAeroOS.Domain.Missions;
using TrigunAeroOS.Domain.Missions.Validation;
using TrigunAeroOS.Domain.Users;
using TrigunAeroOS.Infrastructure.Gis;
using TrigunAeroOS.Infrastructure.Tests.Persistence;
using TrigunAeroOS.Infrastructure.Tests.Security;

namespace TrigunAeroOS.Infrastructure.Tests.Missions;

/// <summary>Blueprint 13.3 "Geospatial" scenarios: geofence shapes, point location and mission checks.</summary>
public sealed class GeofenceTests : IAsyncLifetime
{
    private static readonly CancellationToken Ct = CancellationToken.None;
    private static readonly NtsGeometryService Geometry = new();

    private SecurityHarness _h = null!;
    private MissionService _missions = null!;
    private GeofenceService _geofences = null!;
    private VehicleService _vehicles = null!;

    public async Task InitializeAsync()
    {
        _h = await SecurityHarness.CreateAsync();
        await _h.SignInAdminAsync();
        (_missions, _geofences, _vehicles) = Services(_h.Desk);
    }

    public async Task DisposeAsync() => await _h.DisposeAsync();

    private (MissionService, GeofenceService, VehicleService) Services(Desk desk) =>
        (new MissionService(_h.Db.UnitOfWork, desk.Authorization, Geometry, _h.Clock),
         new GeofenceService(_h.Db.UnitOfWork, desk.Authorization, Geometry, _h.Clock),
         new VehicleService(_h.Db.UnitOfWork, desk.Authorization, _h.Clock));

    private static GeoCoordinate P(double lat, double lon) => new(lat, lon);

    /// <summary>A closed axis-aligned box, corners listed counter-clockwise.</summary>
    private static GeoCoordinate[] Box(double south, double west, double north, double east) =>
        [P(south, west), P(south, east), P(north, east), P(north, west), P(south, west)];

    private static GeofenceInput Zone(GeofenceZoneType type, GeoCoordinate[] exterior, params GeoCoordinate[][] holes) =>
        new("Zone", type, exterior, holes, "Site survey 2026-12");

    private static Waypoint Wp(double lat) => new(P(lat, 20), 50, AltitudeReference.RelativeToHome, 10);

    /// <summary>Three waypoints going north along longitude 20: 10.000, 10.001, 10.002.</summary>
    private async Task<Guid> MissionAsync()
    {
        var vehicle = await _vehicles.CreateAsync("Quad 1", "multirotor", null, null, Ct);
        var mission = await _missions.CreateAsync("Survey A", vehicle, Ct);
        await _missions.SetWaypointsAsync(mission, [Wp(10), Wp(10.001), Wp(10.002)], Ct);
        return mission;
    }

    private static Geofence Fence(GeofenceZoneType type, GeoCoordinate[] exterior, params GeoCoordinate[][] holes) =>
        Geofence.Create(Guid.NewGuid(), Guid.NewGuid(), "Zone", type, exterior, holes, null, Guid.NewGuid(), TestDatabase.T0);

    [Fact]
    public void Point_location_distinguishes_inside_outside_edge_and_hole()
    {
        var fence = Fence(GeofenceZoneType.Exclusion, Box(0, 0, 10, 10), Box(4, 4, 6, 6));

        Assert.Equal(PointLocation.Inside, Geometry.Locate(P(2, 2), fence));
        Assert.Equal(PointLocation.Outside, Geometry.Locate(P(20, 2), fence));
        Assert.Equal(PointLocation.Boundary, Geometry.Locate(P(0, 5), fence));
        Assert.Equal(PointLocation.Outside, Geometry.Locate(P(5, 5), fence));
        Assert.Equal(PointLocation.Boundary, Geometry.Locate(P(4, 5), fence));
    }

    [Fact]
    public void Segment_checks_find_legs_that_pass_through_or_leave_a_zone()
    {
        var box = Fence(GeofenceZoneType.Exclusion, Box(1, 1, 2, 2));

        Assert.True(Geometry.SegmentEntersInterior(P(0, 1.5), P(3, 1.5), box));
        Assert.False(Geometry.SegmentEntersInterior(P(0, 0), P(0, 3), box));
        Assert.False(Geometry.SegmentEntersInterior(P(1, 0), P(1, 3), box)); // runs along the edge only
        Assert.True(Geometry.SegmentStaysWithin(P(1.2, 1.2), P(1.8, 1.8), box));
        Assert.False(Geometry.SegmentStaysWithin(P(1.2, 1.2), P(3, 3), box));
    }

    [Fact]
    public void Topology_problems_are_reported_in_plain_language()
    {
        GeoCoordinate[] bowtie = [P(0, 0), P(1, 1), P(1, 0), P(0, 1), P(0, 0)];
        Assert.Contains("The boundary crosses itself", Assert.Single(Geometry.ValidatePolygon(bowtie, [])), StringComparison.Ordinal);

        Assert.NotEmpty(Geometry.ValidatePolygon(Box(0, 0, 1, 1), [Box(5, 5, 6, 6)]));
        Assert.Empty(Geometry.ValidatePolygon(Box(0, 0, 10, 10), [Box(4, 4, 6, 6)]));
    }

    [Theory]
    [InlineData("open")]
    [InlineData("two_points")]
    [InlineData("antimeridian")]
    public void The_domain_refuses_rings_that_cannot_be_a_valid_area(string kind)
    {
        GeoCoordinate[] ring = kind switch
        {
            "open" => [P(0, 0), P(0, 1), P(1, 1), P(1, 0)],
            "two_points" => [P(0, 0), P(0, 1), P(0, 0), P(0, 1), P(0, 0)],
            _ => [P(0, 179), P(0, -179), P(1, -179), P(1, 179), P(0, 179)],
        };
        Assert.Throws<DomainValidationException>(() => Fence(GeofenceZoneType.Inclusion, ring));
    }

    [Fact]
    public async Task An_invalid_shape_is_refused_with_reasons_and_the_refusal_is_audited()
    {
        var mission = await MissionAsync();
        GeoCoordinate[] bowtie = [P(0, 0), P(1, 1), P(1, 0), P(0, 1), P(0, 0)];

        var result = await _geofences.CreateAsync(mission, Zone(GeofenceZoneType.Exclusion, bowtie), Ct);
        var open = await _geofences.CreateAsync(mission, Zone(GeofenceZoneType.Exclusion, [P(0, 0), P(0, 1), P(1, 1), P(1, 0)]), Ct);

        Assert.False(result.Succeeded);
        Assert.Contains(result.Errors, e => e.Contains("crosses itself", StringComparison.Ordinal));
        Assert.False(open.Succeeded);
        Assert.Empty(await _geofences.ListAsync(mission, Ct));
        var audit = await _h.Desk.Audit.SearchAsync(new AuditQuery(TestDatabase.T0.AddDays(-1), TestDatabase.T0.AddDays(1)) { EventTypePrefix = FlightEventTypes.GeofenceRejected }, PageRequest.First(), Ct);
        Assert.Equal(2, audit.Count);
    }

    [Fact]
    public async Task A_geofence_survives_a_save_and_reload_and_each_edit_bumps_its_version()
    {
        var mission = await MissionAsync();
        var created = await _geofences.CreateAsync(mission, Zone(GeofenceZoneType.Exclusion, Box(0, 0, 10, 10), Box(4, 4, 6, 6)), Ct);
        Assert.True(created.Succeeded, string.Join("; ", created.Errors));

        _h.Db.Reopen();
        (_missions, _geofences, _vehicles) = Services(_h.Desk);
        var loaded = Assert.Single(await _geofences.ListAsync(mission, Ct));
        Assert.Equal(created.Geofence!.Exterior, loaded.Exterior);
        Assert.Equal(created.Geofence.Holes.Single(), loaded.Holes.Single());
        Assert.Equal(1, loaded.Version);

        var updated = await _geofences.UpdateAsync(loaded.Id, Zone(GeofenceZoneType.Inclusion, Box(0, 0, 11, 11)), Ct);
        Assert.Equal(2, updated.Geofence!.Version);
        Assert.Equal(GeofenceZoneType.Inclusion, Assert.Single(await _geofences.ListAsync(mission, Ct)).ZoneType);

        await _geofences.DeleteAsync(loaded.Id, Ct);
        Assert.Empty(await _geofences.ListAsync(mission, Ct));
    }

    [Fact]
    public async Task A_waypoint_inside_an_exclusion_zone_fails_validation_with_a_disclaimer()
    {
        var mission = await MissionAsync();
        await _geofences.CreateAsync(mission, Zone(GeofenceZoneType.Exclusion, Box(10.0005, 19.9995, 10.0015, 20.0005)), Ct);

        var result = await _missions.ValidateAsync(mission, Ct);

        var inside = Assert.Single(result.Errors, e => e.Code == "geofence.inside_exclusion");
        Assert.Equal(1, inside.WaypointIndex);
        Assert.Equal(ValidationLayer.Geometry, inside.Layer);
        Assert.Contains("Planning check only", inside.Message, StringComparison.Ordinal);
        Assert.Contains(result.Errors, e => e.Code == "geofence.path_crosses_exclusion");
    }

    [Fact]
    public async Task A_leg_through_an_exclusion_zone_fails_even_when_no_waypoint_is_inside()
    {
        var mission = await MissionAsync();
        await _geofences.CreateAsync(mission, Zone(GeofenceZoneType.Exclusion, Box(10.0003, 19.9995, 10.0007, 20.0005)), Ct);

        var result = await _missions.ValidateAsync(mission, Ct);

        var crossing = Assert.Single(result.Errors);
        Assert.Equal("geofence.path_crosses_exclusion", crossing.Code);
        Assert.Equal(1, crossing.WaypointIndex);
    }

    [Fact]
    public async Task Waypoints_and_legs_outside_the_inclusion_zones_fail()
    {
        var mission = await MissionAsync();
        await _geofences.CreateAsync(mission, Zone(GeofenceZoneType.Inclusion, Box(9.999, 19.999, 10.0015, 20.001)), Ct);

        var result = await _missions.ValidateAsync(mission, Ct);

        Assert.Equal(["geofence.outside_inclusion", "geofence.path_leaves_inclusion"], result.Errors.Select(e => e.Code).Order(StringComparer.Ordinal));
        Assert.All(result.Errors, e => Assert.Equal(2, e.WaypointIndex));
    }

    [Fact]
    public async Task A_mission_inside_its_inclusion_zone_passes_and_editing_the_zone_withdraws_readiness()
    {
        var mission = await MissionAsync();
        var zone = await _geofences.CreateAsync(mission, Zone(GeofenceZoneType.Inclusion, Box(9.99, 19.99, 10.01, 20.01)), Ct);

        var result = await _missions.ValidateAsync(mission, Ct);
        Assert.True(result.IsValid, string.Join("; ", result.Errors.Select(e => e.Code)));
        Assert.True((await _missions.GetReadinessAsync(mission, Ct)).IsReady);

        await _geofences.UpdateAsync(zone.Geofence!.Id, Zone(GeofenceZoneType.Inclusion, Box(9.98, 19.98, 10.02, 20.02)), Ct);

        var readiness = await _missions.GetReadinessAsync(mission, Ct);
        Assert.False(readiness.IsReady);
        Assert.Contains("geofences", readiness.Reason, StringComparison.Ordinal);
    }

    [Fact]
    public async Task Only_mission_editors_can_change_geofences()
    {
        var mission = await MissionAsync();
        var (_, viewer) = await _h.CreateReadyUserAsync("viewer", UserRole.Viewer, "viewer passphrase 1");
        var (_, forViewer, _) = Services(viewer);

        await Assert.ThrowsAsync<AuthorizationDeniedException>(() => forViewer.CreateAsync(mission, Zone(GeofenceZoneType.Exclusion, Box(0, 0, 1, 1)), Ct));
        Assert.Empty(await forViewer.ListAsync(mission, Ct));
    }
}

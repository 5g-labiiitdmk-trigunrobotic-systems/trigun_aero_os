using TrigunAeroOS.Domain.Common;
using TrigunAeroOS.Domain.Missions;
using static TrigunAeroOS.Domain.Tests.TestTime;

namespace TrigunAeroOS.Domain.Tests;

public sealed class MissionTests
{
    private static readonly Guid Owner = Guid.NewGuid();

    private static Waypoint Wp(double lat, double lon) => new(new GeoCoordinate(lat, lon));

    private static Mission NewMission() => Mission.Create(Guid.NewGuid(), Owner, "Survey A", vehicleId: null, T0);

    [Fact]
    public void New_mission_is_an_empty_draft()
    {
        var m = NewMission();

        Assert.Equal(MissionStatus.Draft, m.Status);
        Assert.Empty(m.Waypoints);
        Assert.Equal(Mission.CurrentSchemaVersion, m.SchemaVersion);
    }

    [Fact]
    public void Waypoints_keep_order_through_insert_move_and_remove()
    {
        var m = NewMission();
        m.AddWaypoint(Wp(1, 1), T0);
        m.AddWaypoint(Wp(3, 3), T0);
        m.InsertWaypoint(1, Wp(2, 2), T0);

        Assert.Equal([1d, 2d, 3d], m.Waypoints.Select(w => w.Coordinate.Latitude));

        m.MoveWaypoint(0, 2, T0);
        Assert.Equal([2d, 3d, 1d], m.Waypoints.Select(w => w.Coordinate.Latitude));

        m.RemoveWaypointAt(1, T0.AddSeconds(1));
        Assert.Equal([2d, 1d], m.Waypoints.Select(w => w.Coordinate.Latitude));
        Assert.Equal(T0.AddSeconds(1), m.UpdatedAtUtc);
    }

    [Fact]
    public void Rejects_positions_outside_the_list()
    {
        var m = NewMission();

        Assert.Throws<DomainValidationException>(() => m.InsertWaypoint(1, Wp(0, 0), T0));
        Assert.Throws<DomainValidationException>(() => m.RemoveWaypointAt(0, T0));
        Assert.Throws<DomainValidationException>(() => m.ReplaceWaypoint(-1, Wp(0, 0), T0));
    }

    [Fact]
    public void Archived_mission_is_read_only_but_can_be_duplicated()
    {
        var m = NewMission();
        m.AddWaypoint(Wp(1, 1), T0);
        m.Archive(T0);

        Assert.Equal(MissionStatus.Archived, m.Status);
        Assert.Throws<DomainValidationException>(() => m.Rename("New", T0));
        Assert.Throws<DomainValidationException>(() => m.AddWaypoint(Wp(2, 2), T0));
        Assert.Throws<DomainValidationException>(() => m.Archive(T0));

        var copy = m.Duplicate(Guid.NewGuid(), Owner, "Survey A (copy)", T0.AddDays(1));
        Assert.Equal(MissionStatus.Draft, copy.Status);
        Assert.NotEqual(m.Id, copy.Id);
        Assert.Single(copy.Waypoints);
        copy.AddWaypoint(Wp(2, 2), T0.AddDays(1));
        Assert.Single(m.Waypoints);
    }

    [Fact]
    public void Rehydrate_rejects_future_schema_versions()
    {
        Assert.Throws<DomainValidationException>(() =>
            Mission.Rehydrate(Guid.NewGuid(), Owner, null, "M", MissionStatus.Draft, Mission.CurrentSchemaVersion + 1, [], T0, T0));
    }

    [Fact]
    public void Rejects_empty_vehicle_id()
    {
        Assert.Throws<DomainValidationException>(() => Mission.Create(Guid.NewGuid(), Owner, "M", Guid.Empty, T0));
    }

    [Fact]
    public void Altitude_requires_a_reference_and_vice_versa()
    {
        var c = new GeoCoordinate(0, 0);

        Assert.Throws<DomainValidationException>(() => new Waypoint(c, altitudeMeters: 50));
        Assert.Throws<DomainValidationException>(() => new Waypoint(c, altitudeReference: AltitudeReference.AboveTerrain));
        Assert.Throws<DomainValidationException>(() => new Waypoint(c, double.NaN, AltitudeReference.RelativeToHome));
        Assert.Throws<DomainValidationException>(() => new Waypoint(c, speedMetersPerSecond: -1));

        var ok = new Waypoint(c, -10, AltitudeReference.AboveMeanSeaLevel, 0);
        Assert.Equal(-10, ok.AltitudeMeters);
    }
}

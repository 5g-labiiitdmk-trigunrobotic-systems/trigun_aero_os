using TrigunAeroOS.Domain.Common;
using TrigunAeroOS.Domain.FlightSessions;
using TrigunAeroOS.Domain.Geofences;
using TrigunAeroOS.Domain.Media;
using TrigunAeroOS.Domain.Telemetry;
using static TrigunAeroOS.Domain.Tests.TestTime;

namespace TrigunAeroOS.Domain.Tests;

/// <summary>Phase 5 domain rules: checkpoints, recovery, geofence shapes, media paths and rejected fields.</summary>
public sealed class FlightDataDomainTests
{
    private static FlightSession Recording() =>
        FlightSession.Start(Guid.NewGuid(), Guid.NewGuid(), Guid.NewGuid(), FlightSessionSource.Simulator, T0);

    private static GeoCoordinate P(double lat, double lon) => new(lat, lon);

    private static GeoCoordinate[] Box(double s, double w, double n, double e) => [P(s, w), P(s, e), P(n, e), P(n, w), P(s, w)];

    private static Geofence Fence(IEnumerable<GeoCoordinate> exterior, IEnumerable<IEnumerable<GeoCoordinate>>? holes = null) =>
        Geofence.Create(Guid.NewGuid(), Guid.NewGuid(), "Zone", GeofenceZoneType.Exclusion, exterior, holes, null, Guid.NewGuid(), T0);

    [Fact]
    public void Checkpoints_only_move_forward_and_only_while_recording()
    {
        var s = Recording();
        s.Checkpoint(100, 0);
        s.Checkpoint(250, 3);

        Assert.Equal(250, s.RecordCount);
        Assert.True(s.HasGaps);
        Assert.Throws<DomainValidationException>(() => s.Checkpoint(200, 3));
        Assert.Throws<DomainValidationException>(() => s.Checkpoint(300, 2));

        s.Complete(T0.AddMinutes(1));
        Assert.Throws<DomainValidationException>(() => s.Checkpoint(400, 3));
    }

    [Fact]
    public void Recovery_needs_at_least_the_checkpointed_records()
    {
        var s = Recording();
        s.Checkpoint(100, 0);
        s.MarkInterrupted(T0.AddMinutes(5), "application_exit");
        Assert.Equal("application_exit", s.EndReason);

        Assert.Throws<DomainValidationException>(() => s.MarkRecovered(99));
        s.MarkRecovered(120);

        Assert.Equal(FlightSessionStatus.Recovered, s.Status);
        Assert.Equal(120, s.RecordCount);
    }

    [Fact]
    public void An_overlong_end_reason_is_refused()
    {
        var s = Recording();
        Assert.Throws<DomainValidationException>(() => s.MarkInterrupted(T0.AddMinutes(1), new string('x', FlightSession.MaxEndReasonLength + 1)));
    }

    [Fact]
    public void Without_fields_nulls_the_values_and_lists_them_once_in_order()
    {
        var sample = new TelemetrySample
        {
            ProtocolId = "trigun-sim/1",
            SourceId = "1",
            ReceivedAtUtc = T0,
            Latitude = 10,
            Longitude = 20,
            HeadingDegrees = 90,
            BatteryVoltage = 16,
        };

        var cleaned = sample.WithoutFields([TelemetryField.Heading, TelemetryField.Position, TelemetryField.Heading]);

        Assert.Equal([TelemetryField.Position, TelemetryField.Heading], cleaned.RejectedFields);
        Assert.Null(cleaned.Latitude);
        Assert.Null(cleaned.Longitude);
        Assert.Null(cleaned.HeadingDegrees);
        Assert.Equal(16, cleaned.BatteryVoltage);
        Assert.Same(sample, sample.WithoutFields([]));
    }

    [Fact]
    public void A_date_range_that_ends_before_it_starts_is_refused()
    {
        Assert.Throws<DomainValidationException>(() => new FlightSessionQuery { StartedFromUtc = T0, StartedToUtc = T0.AddDays(-1) }.Validate());
        Assert.Throws<DomainValidationException>(() => new FlightSessionQuery { Status = (FlightSessionStatus)99 }.Validate());
        new FlightSessionQuery { StartedFromUtc = T0, StartedToUtc = T0 }.Validate();
    }

    [Fact]
    public void A_geofence_keeps_its_rings_and_starts_at_version_one()
    {
        var fence = Fence(Box(0, 0, 10, 10), [Box(4, 4, 6, 6)]);

        Assert.Equal(5, fence.Exterior.Count);
        Assert.Single(fence.Holes);
        Assert.Equal(1, fence.Version);
        Assert.Equal("EPSG:4326", Geofence.Crs);

        fence.Update("Renamed", GeofenceZoneType.Inclusion, Box(0, 0, 11, 11), null, "survey", T0.AddMinutes(1));
        Assert.Equal(2, fence.Version);
        Assert.Empty(fence.Holes);
    }

    [Fact]
    public void A_geofence_with_too_many_holes_is_refused()
    {
        var holes = Enumerable.Range(0, Geofence.MaxHoles + 1).Select(i => (IEnumerable<GeoCoordinate>)Box(0.01 * i, 0, (0.01 * i) + 0.005, 0.005));
        Assert.Throws<DomainValidationException>(() => Fence(Box(0, 0, 10, 10), holes));
    }

    [Fact]
    public void A_geofence_with_a_bad_hole_is_refused()
    {
        Assert.Throws<DomainValidationException>(() => Fence(Box(0, 0, 10, 10), [[P(1, 1), P(1, 2), P(2, 2)]]));
    }

    [Theory]
    [InlineData("day1/photo.png", "day1/photo.png")]
    [InlineData("day1\\clip.mp4", "day1/clip.mp4")]
    [InlineData("a.png", "a.png")]
    public void Media_paths_inside_the_folder_are_accepted_and_normalised(string input, string expected)
    {
        Assert.Equal(expected, MediaFile.CheckRelativePath(input));
    }

    [Theory]
    [InlineData("../app.db")]
    [InlineData("..\\app.db")]
    [InlineData("day1/../../x")]
    [InlineData("/etc/passwd")]
    [InlineData("C:\\x.png")]
    [InlineData("day1//x.png")]
    [InlineData("./x.png")]
    [InlineData("x\u0000.png")]
    [InlineData("")]
    public void Media_paths_that_could_leave_the_folder_are_refused(string input)
    {
        Assert.Throws<DomainValidationException>(() => MediaFile.CheckRelativePath(input));
    }
}

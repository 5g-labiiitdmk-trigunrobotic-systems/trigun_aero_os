using System.Globalization;
using TrigunAeroOS.Desktop.Presentation;
using TrigunAeroOS.Desktop.ViewModels.Pages;
using TrigunAeroOS.Domain.Common;
using TrigunAeroOS.Domain.Connections;
using TrigunAeroOS.Domain.Missions;

namespace TrigunAeroOS.Desktop.Tests;

public sealed class PresentationTests
{
    [Fact]
    public void Missing_values_show_a_dash_never_zero()
    {
        Assert.Equal(Display.Missing, Display.Number(null, "m"));
        Assert.Equal(Display.Missing, Display.Number(double.NaN, "m"));
        Assert.Equal(Display.Missing, Display.Latitude(null));
        Assert.Equal(Display.Missing, Display.Bytes(null));
        Assert.Equal(Display.Missing, Display.Duration(TimeSpan.FromSeconds(-1)));
    }

    [Fact]
    public void Coordinates_show_hemisphere()
    {
        Assert.EndsWith("S", Display.Latitude(-12.5), StringComparison.Ordinal);
        Assert.EndsWith("E", Display.Longitude(77.2), StringComparison.Ordinal);
        Assert.EndsWith("W", Display.Longitude(-0.1), StringComparison.Ordinal);
    }

    [Fact]
    public void Durations_and_sizes_are_readable()
    {
        Assert.Equal("01:02:03", Display.Duration(new TimeSpan(1, 2, 3)));
        Assert.Equal("26:00:00", Display.Duration(TimeSpan.FromHours(26)));
        Assert.Equal("512 B", Display.Bytes(512));
        Assert.Equal(1.5.ToString("F1", CultureInfo.CurrentCulture) + " KB", Display.Bytes(1536));
    }

    [Fact]
    public void Distance_matches_a_known_value()
    {
        // One degree of latitude is about 111.2 km.
        var d = Display.DistanceMeters(28, 77, 29, 77);
        Assert.InRange(d, 111_000, 111_400);
        Assert.Equal(0, Display.DistanceMeters(10, 10, 10, 10), 6);
    }

    [Fact]
    public void Projection_keeps_every_point_inside_the_view()
    {
        (double, double)[] points = [(28.60, 77.20), (28.62, 77.25), (28.61, 77.22)];
        var projection = MapProjection.Fit(points, 400, 300, 20);
        Assert.NotNull(projection);
        foreach (var (lat, lon) in points)
        {
            var p = projection.ToView(lat, lon);
            Assert.InRange(p.X, 19.999, 380.001);
            Assert.InRange(p.Y, 19.999, 280.001);
        }

        // North is up: a higher latitude is drawn higher (smaller Y).
        Assert.True(projection.ToView(28.62, 77.22).Y < projection.ToView(28.60, 77.22).Y);
        Assert.True(projection.MetersPerPixel > 0);
    }

    [Fact]
    public void Projection_turns_a_view_point_back_into_the_same_position()
    {
        var projection = MapProjection.Fit([(15.760, 78.140), (15.766, 78.150)], 800, 600, 40)!;
        var view = projection.ToView(15.7634, 78.1452);
        var (lat, lon) = projection.ToGeo(view.X, view.Y);
        Assert.Equal(15.7634, lat, 9);
        Assert.Equal(78.1452, lon, 9);
    }

    [Fact]
    public void Projection_handles_nothing_and_a_single_point()
    {
        Assert.Null(MapProjection.Fit([], 400, 300));
        Assert.Null(MapProjection.Fit([(1.0, 1.0)], 30, 30, 20));
        var single = MapProjection.Fit([(28.6, 77.2)], 400, 300);
        Assert.NotNull(single);
        Assert.True(single.MetersPerPixel is > 0 and < 10);
    }

    [Fact]
    public void History_is_bounded_and_skips_gaps()
    {
        var history = new TelemetryHistory(3);
        var t = DateTimeOffset.UnixEpoch;
        history.Add(new HistoryPoint(t, 1, 1, 10));
        history.Add(new HistoryPoint(t, null, null, null));
        history.Add(new HistoryPoint(t, 2, 2, 20));
        history.Add(new HistoryPoint(t, 3, 3, 30));

        Assert.Equal([20.0, 30.0], history.Altitudes);
        Assert.Equal(2, history.Track.Count);
    }

    [Fact]
    public void Clearing_the_path_keeps_the_altitudes_and_starts_a_new_trail()
    {
        var history = new TelemetryHistory();
        var t = DateTimeOffset.UnixEpoch;
        history.Add(new HistoryPoint(t, 1, 1, 10));
        history.Add(new HistoryPoint(t, 2, 2, 20));

        history.ClearPositions();

        Assert.Empty(history.Track);
        Assert.Equal([10.0, 20.0], history.Altitudes);
        history.Add(new HistoryPoint(t, 3, 3, 30));
        Assert.Equal([(3.0, 3.0)], history.Track);
    }

    [Fact]
    public void Link_states_map_to_tones()
    {
        Assert.Equal(Tone.Good, LiveSummary.Link(ConnectionState.Connected).Tone);
        Assert.Equal(Tone.Warning, LiveSummary.Link(ConnectionState.Degraded).Tone);
        Assert.Equal(Tone.Bad, LiveSummary.Link(ConnectionState.Faulted).Tone);
        Assert.Equal(Tone.Neutral, LiveSummary.Link(ConnectionState.Disconnected).Tone);
    }

    [Fact]
    public void Overall_is_the_worst_tone_and_ignores_items_that_are_off()
    {
        Assert.Equal(Tone.Good, LiveSummary.Overall([new("a", "Off", Tone.Neutral), new("b", "OK", Tone.Good)]));
        Assert.Equal(Tone.Warning, LiveSummary.Overall([new("a", "x", Tone.Warning), new("b", "OK", Tone.Good)]));
        Assert.Equal(Tone.Bad, LiveSummary.Overall([new("a", "x", Tone.Warning), new("b", "x", Tone.Bad)]));
    }

    [Fact]
    public void Geofence_corners_parse_and_close_the_ring()
    {
        var ring = GeofenceViewModel.ParseCorners("28.6, 77.2\n28.7, 77.2\r\n28.7 77.3\n");
        Assert.Equal(4, ring.Count);
        Assert.Equal(ring[0], ring[^1]);
    }

    [Fact]
    public void Geofence_corners_explain_a_bad_line()
    {
        var ex = Assert.Throws<DomainValidationException>(() => GeofenceViewModel.ParseCorners("28.6, 77.2\nnorth"));
        Assert.Contains("Line 2", ex.Message, StringComparison.Ordinal);
    }

    [Fact]
    public void Waypoint_rows_parse_with_a_dot_and_leave_empty_values_unset()
    {
        var row = new WaypointRow { Number = 1, Latitude = "28.6139", Longitude = "77.2090", Altitude = "", Speed = "" };
        var waypoint = row.ToWaypoint();
        Assert.Equal(28.6139, waypoint.Coordinate.Latitude, 6);
        Assert.Null(waypoint.AltitudeMeters);
        Assert.Equal(AltitudeReference.None, waypoint.AltitudeReference);

        row.Altitude = "120";
        Assert.Equal(AltitudeReference.RelativeToHome, row.ToWaypoint().AltitudeReference);
    }

    [Fact]
    public void Waypoint_rows_reject_text()
    {
        var row = new WaypointRow { Number = 3, Latitude = "abc", Longitude = "77" };
        var ex = Assert.Throws<DomainValidationException>(row.ToWaypoint);
        Assert.Contains("Waypoint 3", ex.Message, StringComparison.Ordinal);
    }
}

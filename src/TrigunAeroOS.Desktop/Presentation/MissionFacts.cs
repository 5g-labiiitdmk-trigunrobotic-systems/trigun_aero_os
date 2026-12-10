using TrigunAeroOS.Domain.Geofences;
using TrigunAeroOS.Domain.Missions;

namespace TrigunAeroOS.Desktop.Presentation;

/// <summary>Plain facts about a mission for its summary card and map.</summary>
public static class MissionFacts
{
    /// <summary>Length of the route through all waypoints, in metres.</summary>
    public static double RouteLengthMeters(IReadOnlyList<Waypoint> waypoints)
    {
        ArgumentNullException.ThrowIfNull(waypoints);
        double total = 0;
        for (var i = 1; i < waypoints.Count; i++)
        {
            total += Display.DistanceMeters(waypoints[i - 1].Coordinate.Latitude, waypoints[i - 1].Coordinate.Longitude, waypoints[i].Coordinate.Latitude, waypoints[i].Coordinate.Longitude);
        }

        return total;
    }

    /// <summary>The highest planned altitude with its reference, or a dash when none is set.</summary>
    public static string HighestAltitude(IReadOnlyList<Waypoint> waypoints)
    {
        ArgumentNullException.ThrowIfNull(waypoints);
        var highest = waypoints.Where(w => w.AltitudeMeters is not null).MaxBy(w => w.AltitudeMeters);
        if (highest is null)
        {
            return Display.Missing;
        }

        var reference = highest.AltitudeReference switch
        {
            AltitudeReference.RelativeToHome => " (relative to home)",
            AltitudeReference.AboveMeanSeaLevel => " (above sea level)",
            AltitudeReference.AboveTerrain => " (above terrain)",
            _ => string.Empty,
        };
        return Display.Number(highest.AltitudeMeters, "m", 0) + reference;
    }

    public static MapZone Zone(Geofence geofence)
    {
        ArgumentNullException.ThrowIfNull(geofence);
        return new MapZone(
            geofence.Name,
            geofence.ZoneType == GeofenceZoneType.Exclusion,
            [.. geofence.Exterior.Select(c => (c.Latitude, c.Longitude))],
            [.. geofence.Holes.Select(h => (IReadOnlyList<(double, double)>)[.. h.Select(c => (c.Latitude, c.Longitude))])]);
    }

    public static MapScene Scene(Mission? mission, IEnumerable<Geofence> geofences, IReadOnlyList<(double Latitude, double Longitude)> track, (double Latitude, double Longitude)? vehicle, double? heading) =>
        new(
            [.. geofences.Select(Zone)],
            mission is null ? [] : [.. mission.Waypoints.Select(w => (w.Coordinate.Latitude, w.Coordinate.Longitude))],
            track,
            vehicle,
            heading);
}

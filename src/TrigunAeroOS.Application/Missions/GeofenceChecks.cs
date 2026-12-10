using TrigunAeroOS.Application.Abstractions.Gis;
using TrigunAeroOS.Domain.Geofences;
using TrigunAeroOS.Domain.Missions;
using TrigunAeroOS.Domain.Missions.Validation;

namespace TrigunAeroOS.Application.Missions;

/// <summary>
/// Checks a route against the mission's own geofences (GEO-003). These are the user's planning
/// boundaries; passing them is not airspace authorisation and does not replace aircraft-side
/// geofencing (blueprint 3.7), and every issue says so.
/// </summary>
internal static class GeofenceChecks
{
    private const string Disclaimer = " Planning check only; not a substitute for aircraft geofencing or airspace authorisation.";

    public static IEnumerable<ValidationIssue> Check(Mission mission, IReadOnlyList<Geofence> geofences, IGeometryService geometry)
    {
        if (geofences.Count == 0 || mission.Waypoints.Count == 0)
        {
            yield break;
        }

        var exclusions = geofences.Where(g => g.ZoneType == GeofenceZoneType.Exclusion).ToArray();
        var inclusions = geofences.Where(g => g.ZoneType == GeofenceZoneType.Inclusion).ToArray();
        var points = mission.Waypoints.Select(w => w.Coordinate).ToArray();

        for (var i = 0; i < points.Length; i++)
        {
            foreach (var zone in exclusions)
            {
                switch (geometry.Locate(points[i], zone))
                {
                    case PointLocation.Inside:
                        yield return Error("geofence.inside_exclusion", $"Waypoint is inside exclusion zone \"{zone.Name}\".", i);
                        break;
                    case PointLocation.Boundary:
                        yield return Warning("geofence.on_boundary", $"Waypoint is on the edge of exclusion zone \"{zone.Name}\".", i);
                        break;
                }
            }

            if (inclusions.Length > 0)
            {
                var locations = inclusions.Select(z => geometry.Locate(points[i], z)).ToArray();
                if (locations.All(l => l == PointLocation.Outside))
                {
                    yield return Error("geofence.outside_inclusion", "Waypoint is outside every inclusion zone.", i);
                }
                else if (!locations.Contains(PointLocation.Inside))
                {
                    yield return Warning("geofence.on_boundary", "Waypoint is on the edge of an inclusion zone.", i);
                }
            }
        }

        // Legs between waypoints, reported on the waypoint the leg ends at.
        for (var i = 1; i < points.Length; i++)
        {
            foreach (var zone in exclusions)
            {
                if (geometry.SegmentEntersInterior(points[i - 1], points[i], zone))
                {
                    yield return Error("geofence.path_crosses_exclusion", $"The leg to this waypoint passes through exclusion zone \"{zone.Name}\".", i);
                }
            }

            if (inclusions.Length > 0 && !inclusions.Any(z => geometry.SegmentStaysWithin(points[i - 1], points[i], z)))
            {
                yield return Error("geofence.path_leaves_inclusion", "The leg to this waypoint leaves the inclusion zones.", i);
            }
        }
    }

    private static ValidationIssue Error(string code, string message, int index) =>
        new(code, IssueSeverity.Error, ValidationLayer.Geometry, message + Disclaimer, index);

    private static ValidationIssue Warning(string code, string message, int index) =>
        new(code, IssueSeverity.Warning, ValidationLayer.Geometry, message + Disclaimer, index);
}

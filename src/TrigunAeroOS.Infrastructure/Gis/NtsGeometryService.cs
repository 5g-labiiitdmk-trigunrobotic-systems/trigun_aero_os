using NetTopologySuite.Algorithm.Locate;
using NetTopologySuite.Geometries;
using NetTopologySuite.Geometries.Prepared;
using NetTopologySuite.Operation.Valid;
using TrigunAeroOS.Application.Abstractions.Gis;
using TrigunAeroOS.Domain.Common;
using TrigunAeroOS.Domain.Geofences;

namespace TrigunAeroOS.Infrastructure.Gis;

/// <summary>
/// NetTopologySuite implementation. X is longitude and Y is latitude, always, so the axis order
/// cannot be mixed up (blueprint 7.5). Built polygons are cached per geofence id and version,
/// with a prepared (indexed) form and bounding box so that checking a 10,000-waypoint mission
/// against large zones stays interactive (Phase 8 performance report).
/// </summary>
internal sealed class NtsGeometryService : IGeometryService
{
    private static readonly GeometryFactory Factory = new(new PrecisionModel(), 4326);
    private readonly System.Collections.Concurrent.ConcurrentDictionary<(Guid, int), Zone> _cache = new();

    public IReadOnlyList<string> ValidatePolygon(IReadOnlyList<GeoCoordinate> exterior, IReadOnlyList<IReadOnlyList<GeoCoordinate>> holes)
    {
        ArgumentNullException.ThrowIfNull(exterior);
        ArgumentNullException.ThrowIfNull(holes);
        Polygon polygon;
        try
        {
            polygon = Build(exterior, holes);
        }
        catch (ArgumentException)
        {
            return ["The boundary is not a valid ring."];
        }

        var error = new IsValidOp(polygon).ValidationError;
        if (error is null)
        {
            return polygon.Area > 0 ? [] : ["The boundary encloses no area."];
        }

        var where = error.Coordinate is { } c ? $" near longitude {c.X:0.#######}, latitude {c.Y:0.#######}" : string.Empty;
        return [$"{Describe(error.ErrorType)}{where}."];
    }

    public PointLocation Locate(GeoCoordinate point, Geofence geofence)
    {
        var zone = ZoneFor(geofence);
        var c = new Coordinate(point.Longitude, point.Latitude);
        if (!zone.Envelope.Covers(c))
        {
            return PointLocation.Outside;
        }

        return zone.Locator.Locate(c) switch
        {
            Location.Interior => PointLocation.Inside,
            Location.Boundary => PointLocation.Boundary,
            _ => PointLocation.Outside,
        };
    }

    public bool SegmentEntersInterior(GeoCoordinate legStart, GeoCoordinate legEnd, Geofence geofence)
    {
        var zone = ZoneFor(geofence);
        var line = Line(legStart, legEnd);

        // Most legs are nowhere near a given zone: rule those out with the prepared intersection test.
        if (!zone.Envelope.Intersects(line.EnvelopeInternal) || !zone.Prepared.Intersects(line))
        {
            return false;
        }

        // DE-9IM pattern: the polygon's interior meets the line's interior. Touching the edge does not count.
        return zone.Polygon.Relate(line, "T********");
    }

    public bool SegmentStaysWithin(GeoCoordinate legStart, GeoCoordinate legEnd, Geofence geofence)
    {
        var zone = ZoneFor(geofence);
        var line = Line(legStart, legEnd);
        return zone.Envelope.Covers(line.EnvelopeInternal) && zone.Prepared.Covers(line);
    }

    private static Geometry Line(GeoCoordinate from, GeoCoordinate to) =>
        from == to
            ? Factory.CreatePoint(new Coordinate(from.Longitude, from.Latitude))
            : Factory.CreateLineString([new Coordinate(from.Longitude, from.Latitude), new Coordinate(to.Longitude, to.Latitude)]);

    private Zone ZoneFor(Geofence geofence)
    {
        ArgumentNullException.ThrowIfNull(geofence);
        return _cache.GetOrAdd((geofence.Id, geofence.Version), _ =>
        {
            var polygon = Build(geofence.Exterior, geofence.Holes);
            return new Zone(polygon, PreparedGeometryFactory.Prepare(polygon), new IndexedPointInAreaLocator(polygon), polygon.EnvelopeInternal);
        });
    }

    private static Polygon Build(IReadOnlyList<GeoCoordinate> exterior, IReadOnlyList<IReadOnlyList<GeoCoordinate>> holes) =>
        Factory.CreatePolygon(Ring(exterior), [.. holes.Select(Ring)]);

    private static LinearRing Ring(IReadOnlyList<GeoCoordinate> points) =>
        Factory.CreateLinearRing([.. points.Select(p => new Coordinate(p.Longitude, p.Latitude))]);

    private static string Describe(TopologyValidationErrors type) => type switch
    {
        TopologyValidationErrors.SelfIntersection or TopologyValidationErrors.RingSelfIntersection => "The boundary crosses itself",
        TopologyValidationErrors.HoleOutsideShell => "A hole lies outside the boundary",
        TopologyValidationErrors.NestedHoles => "A hole lies inside another hole",
        TopologyValidationErrors.DisconnectedInteriors => "Holes split the area into separate parts",
        TopologyValidationErrors.TooFewPoints => "The boundary has too few distinct points",
        TopologyValidationErrors.RingNotClosed => "The boundary does not end where it starts",
        TopologyValidationErrors.InvalidCoordinate => "A coordinate is not a number",
        _ => "The boundary is not a valid polygon",
    };

    private sealed record Zone(Polygon Polygon, IPreparedGeometry Prepared, IndexedPointInAreaLocator Locator, Envelope Envelope);
}

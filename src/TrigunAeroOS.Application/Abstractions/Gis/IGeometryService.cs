using TrigunAeroOS.Domain.Common;
using TrigunAeroOS.Domain.Geofences;

namespace TrigunAeroOS.Application.Abstractions.Gis;

/// <summary>
/// Planar geometry on WGS 84 longitude/latitude (blueprint 7.5), kept behind an interface so the
/// geometry library stays in Infrastructure. Suitable for site-sized areas; geofences that cross
/// the antimeridian are refused by the domain model.
/// </summary>
public interface IGeometryService
{
    /// <summary>Topology problems with a polygon: self-intersection, holes outside the shell, and so on (GEO-002, GEO-004). Empty when valid.</summary>
    IReadOnlyList<string> ValidatePolygon(IReadOnlyList<GeoCoordinate> exterior, IReadOnlyList<IReadOnlyList<GeoCoordinate>> holes);

    /// <summary>Inside, outside or on the boundary (GEO-003). Points in a hole are outside.</summary>
    PointLocation Locate(GeoCoordinate point, Geofence geofence);

    /// <summary>True when the straight segment passes through the polygon's interior.</summary>
    bool SegmentEntersInterior(GeoCoordinate legStart, GeoCoordinate legEnd, Geofence geofence);

    /// <summary>True when the whole segment lies inside or on the polygon.</summary>
    bool SegmentStaysWithin(GeoCoordinate legStart, GeoCoordinate legEnd, Geofence geofence);
}

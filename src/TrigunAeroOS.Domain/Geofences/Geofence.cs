using TrigunAeroOS.Domain.Common;

namespace TrigunAeroOS.Domain.Geofences;

/// <summary>What a geofence means for a mission's route.</summary>
public enum GeofenceZoneType
{
    /// <summary>The route must stay inside.</summary>
    Inclusion = 1,

    /// <summary>The route must stay out.</summary>
    Exclusion = 2,
}

/// <summary>Where a point lies relative to a polygon (GEO-003).</summary>
public enum PointLocation
{
    Outside,
    Boundary,
    Inside,
}

/// <summary>
/// A planning boundary attached to a mission (GEO-001, GEO-005): one polygon in WGS 84
/// longitude/latitude, with optional holes. The domain checks what it can without a geometry
/// library (ranges, closed rings, enough points, no antimeridian crossing); topology such as
/// self-intersection is checked by the geometry service before a geofence is saved (GEO-002, GEO-004).
/// This is planning data only. It is not a substitute for certified aircraft-side geofencing or
/// for airspace authorisation (blueprint 3.7).
/// </summary>
public sealed class Geofence
{
    public const int MaxNameLength = 128;
    public const int MaxSourceLength = 256;
    public const int MaxPointsPerRing = 10_000;
    public const int MaxHoles = 100;
    public const string Crs = "EPSG:4326";

    private Geofence(Guid id, Guid missionId, string name, GeofenceZoneType zoneType, IReadOnlyList<GeoCoordinate> exterior, IReadOnlyList<IReadOnlyList<GeoCoordinate>> holes, string? source, int version, Guid createdByUserId, DateTimeOffset createdAtUtc, DateTimeOffset updatedAtUtc)
    {
        Id = id;
        MissionId = missionId;
        Name = name;
        ZoneType = zoneType;
        Exterior = exterior;
        Holes = holes;
        Source = source;
        Version = version;
        CreatedByUserId = createdByUserId;
        CreatedAtUtc = createdAtUtc;
        UpdatedAtUtc = updatedAtUtc;
    }

    public Guid Id { get; }

    public Guid MissionId { get; }

    public string Name { get; private set; }

    public GeofenceZoneType ZoneType { get; private set; }

    /// <summary>Closed ring: the first and last points are equal.</summary>
    public IReadOnlyList<GeoCoordinate> Exterior { get; private set; }

    public IReadOnlyList<IReadOnlyList<GeoCoordinate>> Holes { get; private set; }

    /// <summary>Where the boundary comes from, for example "Site survey 2026-11, sheet 3".</summary>
    public string? Source { get; private set; }

    /// <summary>Starts at 1 and goes up with every change, so a validation can say which version it used.</summary>
    public int Version { get; private set; }

    public Guid CreatedByUserId { get; }

    public DateTimeOffset CreatedAtUtc { get; }

    public DateTimeOffset UpdatedAtUtc { get; private set; }

    public static Geofence Create(Guid id, Guid missionId, string name, GeofenceZoneType zoneType, IEnumerable<GeoCoordinate> exterior, IEnumerable<IEnumerable<GeoCoordinate>>? holes, string? source, Guid createdByUserId, DateTimeOffset nowUtc)
    {
        Guard.Defined(zoneType, nameof(ZoneType));
        Guard.Utc(nowUtc, nameof(nowUtc));
        return new Geofence(
            Guard.NotEmpty(id, nameof(Id)),
            Guard.NotEmpty(missionId, nameof(MissionId)),
            Guard.RequiredText(name, MaxNameLength, nameof(Name)),
            zoneType,
            Ring(exterior, "The boundary"),
            CheckHoles(holes),
            Guard.OptionalText(source, MaxSourceLength, nameof(Source)),
            1,
            Guard.NotEmpty(createdByUserId, nameof(CreatedByUserId)),
            nowUtc,
            nowUtc);
    }

    public static Geofence Rehydrate(Guid id, Guid missionId, string name, GeofenceZoneType zoneType, IEnumerable<GeoCoordinate> exterior, IEnumerable<IEnumerable<GeoCoordinate>>? holes, string? source, int version, Guid createdByUserId, DateTimeOffset createdAtUtc, DateTimeOffset updatedAtUtc)
    {
        Guard.Defined(zoneType, nameof(ZoneType));
        if (version < 1)
        {
            throw new DomainValidationException("Geofence version must be 1 or more.");
        }

        return new Geofence(
            Guard.NotEmpty(id, nameof(Id)),
            Guard.NotEmpty(missionId, nameof(MissionId)),
            Guard.RequiredText(name, MaxNameLength, nameof(Name)),
            zoneType,
            Ring(exterior, "The boundary"),
            CheckHoles(holes),
            Guard.OptionalText(source, MaxSourceLength, nameof(Source)),
            version,
            Guard.NotEmpty(createdByUserId, nameof(CreatedByUserId)),
            Guard.Utc(createdAtUtc, nameof(CreatedAtUtc)),
            Guard.Utc(updatedAtUtc, nameof(UpdatedAtUtc)));
    }

    /// <summary>Replaces name, type, shape and source together and moves to the next version.</summary>
    public void Update(string name, GeofenceZoneType zoneType, IEnumerable<GeoCoordinate> exterior, IEnumerable<IEnumerable<GeoCoordinate>>? holes, string? source, DateTimeOffset nowUtc)
    {
        Guard.Defined(zoneType, nameof(ZoneType));
        var newName = Guard.RequiredText(name, MaxNameLength, nameof(Name));
        var newExterior = Ring(exterior, "The boundary");
        var newHoles = CheckHoles(holes);
        var newSource = Guard.OptionalText(source, MaxSourceLength, nameof(Source));
        Guard.Utc(nowUtc, nameof(nowUtc));

        Name = newName;
        ZoneType = zoneType;
        Exterior = newExterior;
        Holes = newHoles;
        Source = newSource;
        Version++;
        UpdatedAtUtc = nowUtc;
    }

    private static IReadOnlyList<GeoCoordinate>[] CheckHoles(IEnumerable<IEnumerable<GeoCoordinate>>? holes)
    {
        var list = (holes ?? []).Select((h, i) => Ring(h, $"Hole {i + 1}")).ToArray();
        if (list.Length > MaxHoles)
        {
            throw new DomainValidationException($"A geofence can have at most {MaxHoles} holes.");
        }

        return list;
    }

    private static GeoCoordinate[] Ring(IEnumerable<GeoCoordinate> points, string what)
    {
        ArgumentNullException.ThrowIfNull(points);
        var ring = points.ToArray();
        if (ring.Length > MaxPointsPerRing)
        {
            throw new DomainValidationException($"{what} has more than {MaxPointsPerRing} points.");
        }

        if (ring.Length < 4)
        {
            throw new DomainValidationException($"{what} needs at least three corners and must end where it starts.");
        }

        if (ring[0] != ring[^1])
        {
            throw new DomainValidationException($"{what} must end where it starts (a closed ring).");
        }

        if (ring.Distinct().Count() < 3)
        {
            throw new DomainValidationException($"{what} needs at least three different corners.");
        }

        // Planar checks in longitude/latitude are wrong across the antimeridian; refuse rather than mislead.
        if (ring.Max(p => p.Longitude) - ring.Min(p => p.Longitude) > 180)
        {
            throw new DomainValidationException($"{what} spans more than 180 degrees of longitude (for example, it crosses the antimeridian). Split it into two geofences.");
        }

        return ring;
    }
}

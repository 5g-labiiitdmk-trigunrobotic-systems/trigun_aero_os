namespace TrigunAeroOS.Desktop.Presentation;

/// <summary>A geofence outline for drawing.</summary>
public sealed record MapZone(string Name, bool IsExclusion, IReadOnlyList<(double Latitude, double Longitude)> Exterior, IReadOnlyList<IReadOnlyList<(double Latitude, double Longitude)>> Holes);

/// <summary>Everything the map view draws. Immutable: the view redraws when it is replaced.</summary>
public sealed record MapScene(
    IReadOnlyList<MapZone> Zones,
    IReadOnlyList<(double Latitude, double Longitude)> Waypoints,
    IReadOnlyList<(double Latitude, double Longitude)> Track,
    (double Latitude, double Longitude)? Vehicle,
    double? VehicleHeadingDegrees)
{
    /// <summary>Where the vehicle was first seen on this connection; drawn as the "H" square.</summary>
    public (double Latitude, double Longitude)? Home { get; init; }

    public static MapScene Empty { get; } = new([], [], [], null, null);

    /// <summary>Every point the view should keep in frame.</summary>
    public IEnumerable<(double Latitude, double Longitude)> AllPoints =>
        Zones.SelectMany(z => z.Exterior)
            .Concat(Waypoints)
            .Concat(Track)
            .Concat(Vehicle is { } v ? [v] : [])
            .Concat(Home is { } h ? [h] : []);

    public bool IsEmpty => !AllPoints.Any();
}

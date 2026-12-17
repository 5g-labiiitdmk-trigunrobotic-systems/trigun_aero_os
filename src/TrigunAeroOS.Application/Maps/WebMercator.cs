namespace TrigunAeroOS.Application.Maps;

/// <summary>
/// Web Mercator tile maths (the XYZ scheme used by OpenStreetMap and most web maps).
/// </summary>
public static class WebMercator
{
    /// <summary>Tile edge in pixels.</summary>
    public const int TileSize = 256;

    /// <summary>Latitude limit of the projection.</summary>
    public const double MaxLatitude = 85.05112878;

    private const double EarthCircumferenceMeters = 40_075_016.686;

    /// <summary>Fractional tile column of a longitude.</summary>
    public static double TileX(double longitude, int zoom) => (longitude + 180.0) / 360.0 * (1 << zoom);

    /// <summary>Fractional tile row of a latitude.</summary>
    public static double TileY(double latitude, int zoom)
    {
        var lat = Math.Clamp(latitude, -MaxLatitude, MaxLatitude) * Math.PI / 180.0;
        return (1.0 - (Math.Log(Math.Tan(lat) + (1.0 / Math.Cos(lat))) / Math.PI)) / 2.0 * (1 << zoom);
    }

    /// <summary>Longitude of a tile column's west edge.</summary>
    public static double Longitude(double tileX, int zoom) => (tileX / (1 << zoom) * 360.0) - 180.0;

    /// <summary>Latitude of a tile row's north edge.</summary>
    public static double Latitude(double tileY, int zoom)
    {
        var n = Math.PI - (2.0 * Math.PI * tileY / (1 << zoom));
        return 180.0 / Math.PI * Math.Atan(Math.Sinh(n));
    }

    /// <summary>Ground metres per tile pixel at a latitude and zoom.</summary>
    public static double MetersPerPixel(double latitude, int zoom) =>
        EarthCircumferenceMeters * Math.Cos(latitude * Math.PI / 180.0) / (TileSize * (double)(1 << zoom));

    /// <summary>
    /// The tile zoom whose pixels are closest to (and not coarser than) the given screen
    /// resolution, between 0 and <paramref name="maxZoom"/>.
    /// </summary>
    public static int ZoomFor(double screenMetersPerPixel, double latitude, int maxZoom)
    {
        if (!(screenMetersPerPixel > 0) || !double.IsFinite(screenMetersPerPixel))
        {
            return 0;
        }

        var zoom = Math.Log2(EarthCircumferenceMeters * Math.Cos(latitude * Math.PI / 180.0) / (TileSize * screenMetersPerPixel));
        return (int)Math.Clamp(Math.Ceiling(zoom - 0.25), 0, maxZoom);
    }
}

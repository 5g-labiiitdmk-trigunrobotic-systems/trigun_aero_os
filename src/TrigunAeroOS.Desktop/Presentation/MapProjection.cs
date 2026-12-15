namespace TrigunAeroOS.Desktop.Presentation;

/// <summary>A point in map view coordinates (pixels from the top-left).</summary>
public readonly record struct ViewPoint(double X, double Y);

/// <summary>
/// Fits a set of WGS 84 points into a view rectangle with a simple equirectangular projection,
/// scaled by the cosine of the middle latitude so shapes keep their proportions at mission scale.
/// It is for planning display only: there is no basemap, and distances are not measured from it.
/// </summary>
public sealed class MapProjection
{
    private readonly double _minLat;
    private readonly double _minLon;
    private readonly double _scale;
    private readonly double _cosLat;
    private readonly double _offsetX;
    private readonly double _offsetY;
    private readonly double _height;

    private MapProjection(double minLat, double minLon, double scale, double cosLat, double offsetX, double offsetY, double height)
    {
        _minLat = minLat;
        _minLon = minLon;
        _scale = scale;
        _cosLat = cosLat;
        _offsetX = offsetX;
        _offsetY = offsetY;
        _height = height;
    }

    /// <summary>Metres per view pixel at the middle latitude, for the scale bar.</summary>
    public double MetersPerPixel => _scale <= 0 ? 0 : 111_320 / _scale;

    /// <summary>Builds a projection that shows every point with a margin, or null when there is nothing to show.</summary>
    public static MapProjection? Fit(IEnumerable<(double Latitude, double Longitude)> points, double width, double height, double margin = 24)
    {
        ArgumentNullException.ThrowIfNull(points);
        var list = points.Where(p => double.IsFinite(p.Latitude) && double.IsFinite(p.Longitude)).ToList();
        if (list.Count == 0 || width <= 2 * margin || height <= 2 * margin)
        {
            return null;
        }

        var minLat = list.Min(p => p.Latitude);
        var maxLat = list.Max(p => p.Latitude);
        var minLon = list.Min(p => p.Longitude);
        var maxLon = list.Max(p => p.Longitude);
        var cosLat = Math.Max(0.01, Math.Cos((minLat + maxLat) / 2 * Math.PI / 180));

        // A single point (or a straight north-south line) still gets a sensible zoom: about 200 m across.
        const double MinSpanDegrees = 0.002;
        var spanX = Math.Max((maxLon - minLon) * cosLat, MinSpanDegrees);
        var spanY = Math.Max(maxLat - minLat, MinSpanDegrees);
        var scale = Math.Min((width - (2 * margin)) / spanX, (height - (2 * margin)) / spanY);

        var usedWidth = (maxLon - minLon) * cosLat * scale;
        var usedHeight = (maxLat - minLat) * scale;
        return new MapProjection(minLat, minLon, scale, cosLat, (width - usedWidth) / 2, (height - usedHeight) / 2, height);
    }

    /// <summary>The inverse of <see cref="ToView"/>: the WGS 84 position under a view point.</summary>
    public (double Latitude, double Longitude) ToGeo(double x, double y) =>
        (_minLat + ((_height - _offsetY - y) / _scale), _minLon + ((x - _offsetX) / (_cosLat * _scale)));

    public ViewPoint ToView(double latitude, double longitude) =>
        new(_offsetX + ((longitude - _minLon) * _cosLat * _scale), _height - _offsetY - ((latitude - _minLat) * _scale));
}

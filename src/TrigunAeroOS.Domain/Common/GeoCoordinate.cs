namespace TrigunAeroOS.Domain.Common;

/// <summary>
/// A WGS 84 (EPSG:4326) latitude/longitude in decimal degrees. Only the legal numeric range is
/// checked here; operational limits come from vehicle profiles and approved policy (blueprint 7.4).
/// </summary>
public readonly record struct GeoCoordinate
{
    public GeoCoordinate(double latitude, double longitude)
    {
        if (!double.IsFinite(latitude) || latitude is < -90 or > 90)
        {
            throw new DomainValidationException("Latitude must be a finite number between -90 and 90 degrees.");
        }

        if (!double.IsFinite(longitude) || longitude is < -180 or > 180)
        {
            throw new DomainValidationException("Longitude must be a finite number between -180 and 180 degrees.");
        }

        Latitude = latitude;
        Longitude = longitude;
    }

    public double Latitude { get; }

    public double Longitude { get; }
}

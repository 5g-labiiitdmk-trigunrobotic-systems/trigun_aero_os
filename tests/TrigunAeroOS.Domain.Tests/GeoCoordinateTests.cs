using TrigunAeroOS.Domain.Common;

namespace TrigunAeroOS.Domain.Tests;

public sealed class GeoCoordinateTests
{
    [Theory]
    [InlineData(0, 0)]
    [InlineData(-90, -180)]
    [InlineData(90, 180)]
    [InlineData(12.9716, 77.5946)]
    public void Accepts_legal_range(double lat, double lon)
    {
        var c = new GeoCoordinate(lat, lon);

        Assert.Equal(lat, c.Latitude);
        Assert.Equal(lon, c.Longitude);
    }

    [Theory]
    [InlineData(90.0001, 0)]
    [InlineData(-90.0001, 0)]
    [InlineData(0, 180.0001)]
    [InlineData(0, -180.0001)]
    [InlineData(double.NaN, 0)]
    [InlineData(0, double.PositiveInfinity)]
    public void Rejects_out_of_range_or_non_finite(double lat, double lon)
    {
        Assert.Throws<DomainValidationException>(() => new GeoCoordinate(lat, lon));
    }
}

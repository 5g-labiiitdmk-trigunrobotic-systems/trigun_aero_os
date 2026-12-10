using TrigunAeroOS.Domain.Common;
using TrigunAeroOS.Domain.Missions;
using TrigunAeroOS.Domain.Vehicles;
using static TrigunAeroOS.Domain.Tests.TestTime;

namespace TrigunAeroOS.Domain.Tests;

public sealed class VehicleLimitsTests
{
    [Fact]
    public void A_new_profile_has_no_limits_and_nothing_is_invented()
    {
        var v = VehicleProfile.Create(Guid.NewGuid(), "Quad 1", "multirotor", null, T0);

        Assert.Same(VehicleLimits.None, v.Limits);
        Assert.False(v.Limits.HasAnyLimit);
        Assert.Null(v.Limits.MaxAltitudeMeters);
        Assert.Null(v.Limits.MaxSpeedMetersPerSecond);
        Assert.Null(v.Limits.MaxWaypoints);
        Assert.Empty(v.Limits.SupportedAltitudeReferences);
    }

    [Fact]
    public void Any_limit_needs_a_source_document()
    {
        var ex = Assert.Throws<DomainValidationException>(() => new VehicleLimits(null, AltitudeReference.None, 15, null, null, source: null));
        Assert.Contains("come from", ex.Message, StringComparison.Ordinal);
    }

    [Fact]
    public void Max_altitude_needs_its_reference_and_only_then()
    {
        Assert.Throws<DomainValidationException>(() => new VehicleLimits(120, AltitudeReference.None, null, null, null, "Manual 4.1"));
        Assert.Throws<DomainValidationException>(() => new VehicleLimits(null, AltitudeReference.RelativeToHome, null, null, null, "Manual 4.1"));
        var ok = new VehicleLimits(120, AltitudeReference.RelativeToHome, null, null, null, "Manual 4.1");
        Assert.True(ok.HasAnyLimit);
    }

    [Theory]
    [InlineData(0d)]
    [InlineData(-5d)]
    [InlineData(double.NaN)]
    [InlineData(double.PositiveInfinity)]
    public void Limits_must_be_positive_finite_numbers(double bad)
    {
        Assert.Throws<DomainValidationException>(() => new VehicleLimits(bad, AltitudeReference.AboveMeanSeaLevel, null, null, null, "Manual"));
        Assert.Throws<DomainValidationException>(() => new VehicleLimits(null, AltitudeReference.None, bad, null, null, "Manual"));
    }

    [Theory]
    [InlineData(0)]
    [InlineData(Mission.MaxWaypoints + 1)]
    public void Waypoint_count_limit_must_be_in_range(int bad) =>
        Assert.Throws<DomainValidationException>(() => new VehicleLimits(null, AltitudeReference.None, null, bad, null, "Manual"));

    [Fact]
    public void None_is_not_a_supported_reference_and_undefined_values_are_refused()
    {
        Assert.Throws<DomainValidationException>(() => new VehicleLimits(null, AltitudeReference.None, null, null, [AltitudeReference.None], "Manual"));
        Assert.Throws<DomainValidationException>(() => new VehicleLimits(null, AltitudeReference.None, null, null, [(AltitudeReference)99], "Manual"));
    }

    [Fact]
    public void Equal_limits_compare_equal_regardless_of_reference_order()
    {
        var a = new VehicleLimits(100, AltitudeReference.RelativeToHome, 12, 50, [AltitudeReference.AboveMeanSeaLevel, AltitudeReference.RelativeToHome], "Manual");
        var b = new VehicleLimits(100, AltitudeReference.RelativeToHome, 12, 50, [AltitudeReference.RelativeToHome, AltitudeReference.AboveMeanSeaLevel, AltitudeReference.RelativeToHome], "Manual");
        Assert.Equal(a, b);
        Assert.Equal(a.GetHashCode(), b.GetHashCode());
        Assert.NotEqual(a, new VehicleLimits(100, AltitudeReference.RelativeToHome, 12, 50, null, "Manual"));
    }

    [Fact]
    public void Setting_limits_updates_the_profile_time()
    {
        var v = VehicleProfile.Create(Guid.NewGuid(), "Quad 1", "multirotor", null, T0);
        var limits = new VehicleLimits(null, AltitudeReference.None, 10, null, null, "Manual");
        v.SetLimits(limits, T0.AddMinutes(1));
        Assert.Equal(limits, v.Limits);
        Assert.Equal(T0.AddMinutes(1), v.UpdatedAtUtc);
    }
}

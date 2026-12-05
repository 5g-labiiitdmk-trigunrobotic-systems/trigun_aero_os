using TrigunAeroOS.Domain.Telemetry;
using static TrigunAeroOS.Domain.Tests.TestTime;

namespace TrigunAeroOS.Domain.Tests;

public sealed class TelemetrySampleValidatorTests
{
    private static readonly TimeSpan Skew = TimeSpan.FromSeconds(5);
    private static readonly TimeSpan MaxAge = TimeSpan.FromSeconds(10);

    private static TelemetrySample Sample() => new() { ProtocolId = "test/1", ReceivedAtUtc = T0, SourceTimestampUtc = T0 };

    [Fact]
    public void A_sample_with_only_some_fields_is_fine_and_missing_fields_stay_missing()
    {
        var s = Sample() with { Latitude = 10, Longitude = 20, BatteryRemainingPercent = 55 };
        var check = TelemetrySampleValidator.Check(s, Skew, MaxAge);

        Assert.Empty(check.InvalidFields);
        Assert.Null(check.TimestampProblem);
        Assert.Equal([TelemetryField.Position, TelemetryField.BatteryRemaining], s.PresentFields().Order());
    }

    [Theory]
    [InlineData(91, 0)]
    [InlineData(-91, 0)]
    [InlineData(0, 180.5)]
    public void Impossible_positions_are_invalid(double lat, double lon)
    {
        var check = TelemetrySampleValidator.Check(Sample() with { Latitude = lat, Longitude = lon }, Skew, MaxAge);
        Assert.Equal(TelemetryRejection.OutOfRange, check.InvalidFields[TelemetryField.Position]);
    }

    [Fact]
    public void Half_a_position_is_invalid()
    {
        var check = TelemetrySampleValidator.Check(Sample() with { Latitude = 10 }, Skew, MaxAge);
        Assert.False(check.IsFieldValid(TelemetryField.Position));
    }

    [Fact]
    public void One_bad_field_does_not_discard_the_others()
    {
        var s = Sample() with { HeadingDegrees = 650, GroundSpeedMetersPerSecond = 12, PitchDegrees = double.NaN, BatteryRemainingPercent = 101 };
        var check = TelemetrySampleValidator.Check(s, Skew, MaxAge);

        Assert.Equal(TelemetryRejection.OutOfRange, check.InvalidFields[TelemetryField.Heading]);
        Assert.Equal(TelemetryRejection.NotANumber, check.InvalidFields[TelemetryField.Pitch]);
        Assert.Equal(TelemetryRejection.OutOfRange, check.InvalidFields[TelemetryField.BatteryRemaining]);
        Assert.True(check.IsFieldValid(TelemetryField.GroundSpeed));
    }

    [Fact]
    public void Timestamps_from_the_future_or_too_old_are_flagged()
    {
        Assert.Equal(TelemetryRejection.TimestampInFuture, TelemetrySampleValidator.Check(Sample() with { SourceTimestampUtc = T0.AddSeconds(6) }, Skew, MaxAge).TimestampProblem);
        Assert.Equal(TelemetryRejection.TimestampTooOld, TelemetrySampleValidator.Check(Sample() with { SourceTimestampUtc = T0.AddSeconds(-11) }, Skew, MaxAge).TimestampProblem);
        Assert.Null(TelemetrySampleValidator.Check(Sample() with { SourceTimestampUtc = null }, Skew, MaxAge).TimestampProblem);
    }
}

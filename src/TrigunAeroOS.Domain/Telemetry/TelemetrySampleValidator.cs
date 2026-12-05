namespace TrigunAeroOS.Domain.Telemetry;

/// <summary>Why a field or a whole sample was not accepted.</summary>
public enum TelemetryRejection
{
    OutOfRange,
    NotANumber,
    TimestampInFuture,
    TimestampTooOld,
}

/// <summary>The result of checking one sample: which fields to accept, and which to mark Invalid.</summary>
public sealed record TelemetryCheck(IReadOnlyDictionary<TelemetryField, TelemetryRejection> InvalidFields, TelemetryRejection? TimestampProblem)
{
    public bool IsFieldValid(TelemetryField field) => !InvalidFields.ContainsKey(field);
}

/// <summary>
/// Range and timestamp checks for normalised telemetry (TEL-002, TEL-007). The ranges are
/// physical or definitional (latitude is -90 to 90, a percentage is 0 to 100), never
/// operational limits. One bad field does not discard the rest of the message.
/// </summary>
public static class TelemetrySampleValidator
{
    /// <summary>Lowest altitude accepted as a reading (below the Dead Sea shore, with margin).</summary>
    public const double MinAltitudeMeters = -1_000;

    /// <summary>Highest altitude accepted as a reading; a sanity bound on sensor output, not a flight limit.</summary>
    public const double MaxAltitudeMeters = 100_000;

    public static TelemetryCheck Check(TelemetrySample sample, TimeSpan maxClockSkew, TimeSpan maxSourceAge)
    {
        ArgumentNullException.ThrowIfNull(sample);
        var invalid = new Dictionary<TelemetryField, TelemetryRejection>();

        if (sample.Latitude is not null || sample.Longitude is not null)
        {
            if ((Problem(sample.Latitude, -90, 90) ?? Problem(sample.Longitude, -180, 180)) is { } p)
            {
                invalid[TelemetryField.Position] = p;
            }
            else if (sample.Latitude is null || sample.Longitude is null)
            {
                invalid[TelemetryField.Position] = TelemetryRejection.NotANumber;
            }
        }

        Add(invalid, TelemetryField.AltitudeMsl, sample.AltitudeMslMeters, MinAltitudeMeters, MaxAltitudeMeters);
        Add(invalid, TelemetryField.AltitudeRelative, sample.AltitudeRelativeMeters, -MaxAltitudeMeters, MaxAltitudeMeters);
        Add(invalid, TelemetryField.GroundSpeed, sample.GroundSpeedMetersPerSecond, 0, 1_000);
        Add(invalid, TelemetryField.Heading, sample.HeadingDegrees, 0, 360);
        Add(invalid, TelemetryField.Roll, sample.RollDegrees, -180, 180);
        Add(invalid, TelemetryField.Pitch, sample.PitchDegrees, -90, 90);
        Add(invalid, TelemetryField.BatteryVoltage, sample.BatteryVoltage, 0, 1_000);
        Add(invalid, TelemetryField.BatteryRemaining, sample.BatteryRemainingPercent, 0, 100);

        TelemetryRejection? timestamp = null;
        if (sample.SourceTimestampUtc is { } source)
        {
            if (source - sample.ReceivedAtUtc > maxClockSkew)
            {
                timestamp = TelemetryRejection.TimestampInFuture;
            }
            else if (sample.ReceivedAtUtc - source > maxSourceAge)
            {
                timestamp = TelemetryRejection.TimestampTooOld;
            }
        }

        return new TelemetryCheck(invalid, timestamp);
    }

    private static void Add(Dictionary<TelemetryField, TelemetryRejection> invalid, TelemetryField field, double? value, double min, double max)
    {
        if (Problem(value, min, max) is { } problem)
        {
            invalid[field] = problem;
        }
    }

    private static TelemetryRejection? Problem(double? value, double min, double max) => value switch
    {
        null => null,
        { } v when !double.IsFinite(v) => TelemetryRejection.NotANumber,
        { } v when v < min || v > max => TelemetryRejection.OutOfRange,
        _ => null,
    };
}

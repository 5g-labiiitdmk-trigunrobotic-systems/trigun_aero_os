using TrigunAeroOS.Domain.Common;

namespace TrigunAeroOS.Domain.Telemetry;

/// <summary>
/// One decoded telemetry message, normalised into application-owned units (TEL-003):
/// degrees, metres, metres per second, volts and percent. A field the message did not carry
/// is null; null never means zero (blueprint 7.1). Values are not range-checked here; the
/// <see cref="TelemetrySampleValidator"/> does that and reports which fields were unusable.
/// </summary>
public sealed record TelemetrySample
{
    /// <summary>Identifies the adapter, for example "trigun-sim/1".</summary>
    public required string ProtocolId { get; init; }

    /// <summary>The vehicle or source identifier the protocol reported, if any.</summary>
    public string? SourceId { get; init; }

    /// <summary>Protocol sequence number, when the protocol has one.</summary>
    public int? Sequence { get; init; }

    /// <summary>Time stamped by the sender, when the protocol carries one.</summary>
    public DateTimeOffset? SourceTimestampUtc { get; init; }

    /// <summary>Local UTC time the frame was decoded. Always set.</summary>
    public required DateTimeOffset ReceivedAtUtc { get; init; }

    public bool IsHeartbeat { get; init; }

    /// <summary>Fields the sender reported but that failed validation. Their values are removed (set to null) before the sample is passed on.</summary>
    public IReadOnlyList<TelemetryField> RejectedFields { get; init; } = [];

    public double? Latitude { get; init; }

    public double? Longitude { get; init; }

    public double? AltitudeMslMeters { get; init; }

    public double? AltitudeRelativeMeters { get; init; }

    public double? GroundSpeedMetersPerSecond { get; init; }

    /// <summary>Course over ground, 0 to 360 degrees from true north.</summary>
    public double? HeadingDegrees { get; init; }

    public double? RollDegrees { get; init; }

    public double? PitchDegrees { get; init; }

    public double? BatteryVoltage { get; init; }

    public double? BatteryRemainingPercent { get; init; }

    /// <summary>A copy with the given fields' values removed and listed in <see cref="RejectedFields"/>.</summary>
    public TelemetrySample WithoutFields(IEnumerable<TelemetryField> fields)
    {
        ArgumentNullException.ThrowIfNull(fields);
        var rejected = fields.Distinct().Order().ToArray();
        if (rejected.Length == 0)
        {
            return this;
        }

        var s = this with { RejectedFields = rejected };
        foreach (var field in rejected)
        {
            s = field switch
            {
                TelemetryField.Heartbeat => s,
                TelemetryField.Position => s with { Latitude = null, Longitude = null },
                TelemetryField.AltitudeMsl => s with { AltitudeMslMeters = null },
                TelemetryField.AltitudeRelative => s with { AltitudeRelativeMeters = null },
                TelemetryField.GroundSpeed => s with { GroundSpeedMetersPerSecond = null },
                TelemetryField.Heading => s with { HeadingDegrees = null },
                TelemetryField.Roll => s with { RollDegrees = null },
                TelemetryField.Pitch => s with { PitchDegrees = null },
                TelemetryField.BatteryVoltage => s with { BatteryVoltage = null },
                TelemetryField.BatteryRemaining => s with { BatteryRemainingPercent = null },
                _ => s,
            };
        }

        return s;
    }

    /// <summary>The fields this sample carries a value for (valid or not).</summary>
    public IEnumerable<TelemetryField> PresentFields()
    {
        if (IsHeartbeat)
        {
            yield return TelemetryField.Heartbeat;
        }

        if (Latitude is not null || Longitude is not null)
        {
            yield return TelemetryField.Position;
        }

        if (AltitudeMslMeters is not null)
        {
            yield return TelemetryField.AltitudeMsl;
        }

        if (AltitudeRelativeMeters is not null)
        {
            yield return TelemetryField.AltitudeRelative;
        }

        if (GroundSpeedMetersPerSecond is not null)
        {
            yield return TelemetryField.GroundSpeed;
        }

        if (HeadingDegrees is not null)
        {
            yield return TelemetryField.Heading;
        }

        if (RollDegrees is not null)
        {
            yield return TelemetryField.Roll;
        }

        if (PitchDegrees is not null)
        {
            yield return TelemetryField.Pitch;
        }

        if (BatteryVoltage is not null)
        {
            yield return TelemetryField.BatteryVoltage;
        }

        if (BatteryRemainingPercent is not null)
        {
            yield return TelemetryField.BatteryRemaining;
        }
    }

    /// <summary>The position as a coordinate, or null when it is missing or out of range.</summary>
    public GeoCoordinate? Position =>
        Latitude is { } lat && Longitude is { } lon && double.IsFinite(lat) && double.IsFinite(lon) && lat is >= -90 and <= 90 && lon is >= -180 and <= 180
            ? new GeoCoordinate(lat, lon)
            : null;
}

using TrigunAeroOS.Domain.Common;
using TrigunAeroOS.Domain.Telemetry;

namespace TrigunAeroOS.Application.Telemetry;

/// <summary>
/// The latest reading of one field and how far it can be trusted (blueprint 7.3).
/// <see cref="Value"/> and <see cref="Position"/> are null unless <see cref="Validity"/> is Valid or Stale.
/// </summary>
public sealed record FieldReading(
    TelemetryField Field,
    TelemetryValidity Validity,
    double? Value,
    GeoCoordinate? Position,
    DateTimeOffset? SourceTimestampUtc,
    DateTimeOffset? ReceivedAtUtc,
    TimeSpan? Age,
    string? ProtocolId);

/// <summary>Health of the telemetry itself, separate from the connection state (TEL-005).</summary>
public enum TelemetryHealth
{
    /// <summary>No valid telemetry since the connection started.</summary>
    NoData,
    Fresh,

    /// <summary>Valid telemetry was received, but none recently.</summary>
    Stale,
}

public sealed record TelemetrySnapshot(TelemetryHealth Health, IReadOnlyDictionary<TelemetryField, FieldReading> Fields)
{
    public FieldReading this[TelemetryField field] => Fields[field];
}

/// <summary>
/// Latest-state cache with freshness (blueprint 7.1 step 8, 7.3). Ages are measured with the
/// monotonic clock so a wall-clock change cannot make old data look new. Thread-safe.
/// </summary>
public sealed class TelemetryState(TimeProvider timeProvider, Func<TelemetryField, TimeSpan> staleAfter)
{
    private readonly Lock _gate = new();
    private readonly Dictionary<TelemetryField, Entry> _entries = [];
    private long? _lastValidTimestamp;

    /// <summary>Applies a checked sample: valid fields update their value, invalid fields become Invalid.</summary>
    public void Apply(TelemetrySample sample, TelemetryCheck check)
    {
        ArgumentNullException.ThrowIfNull(sample);
        ArgumentNullException.ThrowIfNull(check);
        var now = timeProvider.GetTimestamp();
        lock (_gate)
        {
            foreach (var field in sample.PresentFields())
            {
                if (!check.IsFieldValid(field))
                {
                    _entries[field] = new Entry(false, null, null, sample, now);
                    continue;
                }

                _entries[field] = field == TelemetryField.Position
                    ? new Entry(true, null, sample.Position, sample, now)
                    : new Entry(true, ValueOf(sample, field), null, sample, now);
                _lastValidTimestamp = now;
            }
        }
    }

    /// <summary>Forgets everything, so a new or re-established connection starts from Unknown.</summary>
    public void Reset()
    {
        lock (_gate)
        {
            _entries.Clear();
            _lastValidTimestamp = null;
        }
    }

    public TelemetrySnapshot Snapshot()
    {
        var now = timeProvider.GetTimestamp();
        lock (_gate)
        {
            var fields = new Dictionary<TelemetryField, FieldReading>();
            foreach (var field in Enum.GetValues<TelemetryField>())
            {
                if (!_entries.TryGetValue(field, out var e))
                {
                    fields[field] = new FieldReading(field, TelemetryValidity.Unknown, null, null, null, null, null, null);
                    continue;
                }

                var age = timeProvider.GetElapsedTime(e.ReceivedTimestamp, now);
                var validity = !e.IsValid ? TelemetryValidity.Invalid
                    : age > staleAfter(field) ? TelemetryValidity.Stale
                    : TelemetryValidity.Valid;
                fields[field] = new FieldReading(
                    field,
                    validity,
                    e.IsValid ? e.Value : null,
                    e.IsValid ? e.Position : null,
                    e.Sample.SourceTimestampUtc,
                    e.Sample.ReceivedAtUtc,
                    age,
                    e.Sample.ProtocolId);
            }

            var health = _lastValidTimestamp is not { } last ? TelemetryHealth.NoData
                : timeProvider.GetElapsedTime(last, now) > staleAfter(TelemetryField.Heartbeat) ? TelemetryHealth.Stale
                : TelemetryHealth.Fresh;
            return new TelemetrySnapshot(health, fields);
        }
    }

    private static double? ValueOf(TelemetrySample s, TelemetryField field) => field switch
    {
        TelemetryField.Heartbeat => null,
        TelemetryField.AltitudeMsl => s.AltitudeMslMeters,
        TelemetryField.AltitudeRelative => s.AltitudeRelativeMeters,
        TelemetryField.GroundSpeed => s.GroundSpeedMetersPerSecond,
        TelemetryField.Heading => s.HeadingDegrees,
        TelemetryField.Roll => s.RollDegrees,
        TelemetryField.Pitch => s.PitchDegrees,
        TelemetryField.BatteryVoltage => s.BatteryVoltage,
        TelemetryField.BatteryRemaining => s.BatteryRemainingPercent,
        _ => null,
    };

    private sealed record Entry(bool IsValid, double? Value, GeoCoordinate? Position, TelemetrySample Sample, long ReceivedTimestamp);
}

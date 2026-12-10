using TrigunAeroOS.Domain.Telemetry;

namespace TrigunAeroOS.Domain.FlightSessions;

/// <summary>
/// One recorded telemetry sample (LOG-002). <see cref="Index"/> counts from 0 within a session with
/// no gaps, so a missing or duplicated row shows up as a broken sequence during recovery.
/// Samples the recorder could not keep are counted on the session, never left as silent gaps.
/// </summary>
public sealed record FlightRecord(Guid SessionId, long Index, TelemetrySample Sample);

/// <summary>Aggregates over a session's records, computed in the database (blueprint 7.9).</summary>
public sealed record FlightSessionSummary(
    Guid SessionId,
    long RecordCount,
    DateTimeOffset? FirstReceivedAtUtc,
    DateTimeOffset? LastReceivedAtUtc,
    long PositionCount,
    double? MinLatitude,
    double? MinLongitude,
    double? MaxLatitude,
    double? MaxLongitude,
    double? MaxAltitudeRelativeMeters,
    double? MaxAltitudeMslMeters,
    double? MaxGroundSpeedMetersPerSecond,
    double? MinBatteryRemainingPercent,
    long RecordsWithRejectedFields)
{
    public TimeSpan? Duration => FirstReceivedAtUtc is { } first && LastReceivedAtUtc is { } last ? last - first : null;
}

/// <summary>
/// Filters for the flight history list. All are optional; dates apply to the start time, and the
/// range includes <see cref="StartedFromUtc"/> but not <see cref="StartedToUtc"/>.
/// </summary>
public sealed record FlightSessionQuery
{
    public Guid? VehicleId { get; init; }

    public FlightSessionStatus? Status { get; init; }

    public FlightSessionSource? Source { get; init; }

    public DateTimeOffset? StartedFromUtc { get; init; }

    public DateTimeOffset? StartedToUtc { get; init; }

    /// <summary>Throws when the filter cannot be meaningful, so bad input never reaches SQL.</summary>
    public void Validate()
    {
        if (Status is { } status)
        {
            Common.Guard.Defined(status, nameof(Status));
        }

        if (Source is { } source)
        {
            Common.Guard.Defined(source, nameof(Source));
        }

        if (StartedFromUtc is { } from && StartedToUtc is { } to && to < from)
        {
            throw new Common.DomainValidationException("The end of the date range is before its start.");
        }
    }
}

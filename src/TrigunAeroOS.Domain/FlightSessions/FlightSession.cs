using TrigunAeroOS.Domain.Common;

namespace TrigunAeroOS.Domain.FlightSessions;

/// <summary>
/// A flight-recording session record (LOG-001, LOG-004). Telemetry rows attach to it in Phase 5.
/// State changes follow an explicit transition table rather than free status writes.
/// </summary>
public sealed class FlightSession
{
    private FlightSession(Guid id, Guid vehicleId, Guid operatorUserId, FlightSessionSource source, FlightSessionStatus status, DateTimeOffset startedAtUtc, DateTimeOffset? endedAtUtc)
    {
        Id = id;
        VehicleId = vehicleId;
        OperatorUserId = operatorUserId;
        Source = source;
        Status = status;
        StartedAtUtc = startedAtUtc;
        EndedAtUtc = endedAtUtc;
    }

    public Guid Id { get; }

    public Guid VehicleId { get; }

    public Guid OperatorUserId { get; }

    public FlightSessionSource Source { get; }

    public FlightSessionStatus Status { get; private set; }

    public DateTimeOffset StartedAtUtc { get; }

    public DateTimeOffset? EndedAtUtc { get; private set; }

    public static FlightSession Start(Guid id, Guid vehicleId, Guid operatorUserId, FlightSessionSource source, DateTimeOffset nowUtc)
    {
        Guard.Defined(source, nameof(Source));
        return new FlightSession(
            Guard.NotEmpty(id, nameof(Id)),
            Guard.NotEmpty(vehicleId, nameof(VehicleId)),
            Guard.NotEmpty(operatorUserId, nameof(OperatorUserId)),
            source,
            FlightSessionStatus.Recording,
            Guard.Utc(nowUtc, nameof(nowUtc)),
            endedAtUtc: null);
    }

    public static FlightSession Rehydrate(Guid id, Guid vehicleId, Guid operatorUserId, FlightSessionSource source, FlightSessionStatus status, DateTimeOffset startedAtUtc, DateTimeOffset? endedAtUtc)
    {
        Guard.Defined(source, nameof(Source));
        Guard.Defined(status, nameof(Status));
        Guard.Utc(startedAtUtc, nameof(StartedAtUtc));
        if (endedAtUtc is { } ended)
        {
            Guard.Utc(ended, nameof(EndedAtUtc));
            EnsureEndNotBeforeStart(startedAtUtc, ended);
        }

        return new FlightSession(
            Guard.NotEmpty(id, nameof(Id)),
            Guard.NotEmpty(vehicleId, nameof(VehicleId)),
            Guard.NotEmpty(operatorUserId, nameof(OperatorUserId)),
            source,
            status,
            startedAtUtc,
            endedAtUtc);
    }

    /// <summary>Normal stop.</summary>
    public void Complete(DateTimeOffset nowUtc)
    {
        TransitionTo(FlightSessionStatus.Completed);
        SetEnd(nowUtc);
    }

    /// <summary>
    /// Marks a session that was still "Recording" when the application last stopped. The end time
    /// is the time of discovery, not a guess at when recording really stopped; the true end comes
    /// from the last stored telemetry once recording exists (Phase 5).
    /// </summary>
    public void MarkInterrupted(DateTimeOffset discoveredAtUtc)
    {
        TransitionTo(FlightSessionStatus.Interrupted);
        SetEnd(discoveredAtUtc < StartedAtUtc ? StartedAtUtc : discoveredAtUtc);
    }

    public void MarkRecovered() => TransitionTo(FlightSessionStatus.Recovered);

    public void MarkCorrupt() => TransitionTo(FlightSessionStatus.Corrupt);

    private void SetEnd(DateTimeOffset nowUtc)
    {
        Guard.Utc(nowUtc, nameof(nowUtc));
        EnsureEndNotBeforeStart(StartedAtUtc, nowUtc);
        EndedAtUtc = nowUtc;
    }

    private void TransitionTo(FlightSessionStatus next)
    {
        var allowed = (Status, next) switch
        {
            (FlightSessionStatus.Recording, FlightSessionStatus.Completed) => true,
            (FlightSessionStatus.Recording, FlightSessionStatus.Interrupted) => true,
            (FlightSessionStatus.Interrupted, FlightSessionStatus.Recovered) => true,
            (FlightSessionStatus.Interrupted, FlightSessionStatus.Corrupt) => true,
            (FlightSessionStatus.Completed, FlightSessionStatus.Corrupt) => true,
            (FlightSessionStatus.Recovered, FlightSessionStatus.Corrupt) => true,
            _ => false,
        };

        if (!allowed)
        {
            throw new DomainValidationException($"A flight session cannot move from {Status} to {next}.");
        }

        Status = next;
    }

    private static void EnsureEndNotBeforeStart(DateTimeOffset start, DateTimeOffset end)
    {
        if (end < start)
        {
            throw new DomainValidationException("A flight session cannot end before it starts.");
        }
    }
}

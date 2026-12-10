using TrigunAeroOS.Domain.Common;

namespace TrigunAeroOS.Domain.FlightSessions;

/// <summary>
/// A flight-recording session record (LOG-001, LOG-004). Telemetry rows attach to it in Phase 5.
/// State changes follow an explicit transition table rather than free status writes.
/// </summary>
public sealed class FlightSession
{
    public const int MaxEndReasonLength = 64;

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

    /// <summary>Records durably written so far (updated at each checkpoint).</summary>
    public long RecordCount { get; private set; }

    /// <summary>Samples that could not be recorded because the buffer was full or a write failed (blueprint 12: never discard silently).</summary>
    public long DroppedRecordCount { get; private set; }

    /// <summary>Why recording ended early, for example "storage_full". Null for a normal stop.</summary>
    public string? EndReason { get; private set; }

    /// <summary>True when some samples were not recorded, so the record has gaps.</summary>
    public bool HasGaps => DroppedRecordCount > 0;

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

    public static FlightSession Rehydrate(
        Guid id,
        Guid vehicleId,
        Guid operatorUserId,
        FlightSessionSource source,
        FlightSessionStatus status,
        DateTimeOffset startedAtUtc,
        DateTimeOffset? endedAtUtc,
        long recordCount = 0,
        long droppedRecordCount = 0,
        string? endReason = null)
    {
        if (recordCount < 0 || droppedRecordCount < 0)
        {
            throw new DomainValidationException("Record counts cannot be negative.");
        }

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
            endedAtUtc)
        {
            RecordCount = recordCount,
            DroppedRecordCount = droppedRecordCount,
            EndReason = Guard.OptionalText(endReason, MaxEndReasonLength, nameof(EndReason)),
        };
    }

    /// <summary>Stores progress at a durable checkpoint. Counts only ever grow.</summary>
    public void Checkpoint(long recordCount, long droppedRecordCount)
    {
        if (Status != FlightSessionStatus.Recording)
        {
            throw new DomainValidationException("Only a session that is recording can take a checkpoint.");
        }

        if (recordCount < RecordCount || droppedRecordCount < DroppedRecordCount)
        {
            throw new DomainValidationException("Record counts cannot go down.");
        }

        RecordCount = recordCount;
        DroppedRecordCount = droppedRecordCount;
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
    public void MarkInterrupted(DateTimeOffset discoveredAtUtc, string? reason = null)
    {
        var checkedReason = Guard.OptionalText(reason, MaxEndReasonLength, nameof(EndReason));
        TransitionTo(FlightSessionStatus.Interrupted);
        EndReason = checkedReason;
        SetEnd(discoveredAtUtc < StartedAtUtc ? StartedAtUtc : discoveredAtUtc);
    }

    /// <summary>
    /// After an interruption, records that passed the integrity check are kept and the session is
    /// marked Recovered with the verified count (LOG-004).
    /// </summary>
    public void MarkRecovered(long verifiedRecordCount)
    {
        if (verifiedRecordCount < RecordCount)
        {
            throw new DomainValidationException("Fewer records were found than the last checkpoint promised; the session is corrupt, not recovered.");
        }

        TransitionTo(FlightSessionStatus.Recovered);
        RecordCount = verifiedRecordCount;
    }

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

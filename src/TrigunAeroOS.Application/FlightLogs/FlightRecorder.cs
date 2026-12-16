using System.Threading.Channels;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using TrigunAeroOS.Application.Abstractions.Persistence;
using TrigunAeroOS.Application.Audit;
using TrigunAeroOS.Application.Security;
using TrigunAeroOS.Application.Settings;
using TrigunAeroOS.Application.Telemetry;
using TrigunAeroOS.Domain.Audit;
using TrigunAeroOS.Domain.FlightSessions;
using TrigunAeroOS.Domain.Security;
using TrigunAeroOS.Domain.Telemetry;

namespace TrigunAeroOS.Application.FlightLogs;

public enum RecorderState
{
    Idle,
    Recording,
    Stopping,

    /// <summary>The last recording ended because writes failed (for example, the disk is full).</summary>
    Failed,
}

/// <summary>What the recorder is doing, for diagnostics (blueprint 12).</summary>
public sealed record RecorderStatus(
    RecorderState State,
    Guid? SessionId,
    long RecordsWritten,
    long RecordsDropped,
    long Batches,
    long BusyRetries,
    DateTimeOffset? LastCheckpointUtc,
    string? LastError);

/// <summary>
/// Records validated telemetry into a flight session (LOG-001 to LOG-003, blueprint 7.6). One
/// recording at a time. Samples arrive through a bounded queue from the telemetry pipeline; a
/// background writer stores them in batched transactions. Every batch is a durable checkpoint:
/// it updates the session's record and drop counts in the same transaction, so a crash loses at
/// most one batch and recovery can tell exactly what survived. A slow disk never blocks the
/// receive loop: if the queue fills, the oldest samples are dropped and counted, and the session
/// is marked as having gaps. If the disk fills or the database stays busy, recording stops and
/// the session is marked Interrupted with the reason.
/// </summary>
public sealed partial class FlightRecorder : IAsyncDisposable
{
    public const string StorageFullReason = "storage_full";
    public const string WriteFailedReason = "write_failed";

    private readonly TelemetryConnectionManager _telemetry;
    private readonly AuthorizationService _authorization;
    private readonly IUnitOfWorkFactory _unitOfWork;
    private readonly TimeProvider _time;
    private readonly ILogger<FlightRecorder> _logger;
    private readonly RecordingSettings _settings;
    private readonly SemaphoreSlim _lifecycle = new(1, 1);
    private readonly Lock _gate = new();

    private Active? _active;
    private RecorderStatus _status = new(RecorderState.Idle, null, 0, 0, 0, 0, null, null);

    public FlightRecorder(
        TelemetryConnectionManager telemetry,
        AuthorizationService authorization,
        IUnitOfWorkFactory unitOfWork,
        IOptions<AppSettings> settings,
        TimeProvider time,
        ILogger<FlightRecorder> logger)
    {
        ArgumentNullException.ThrowIfNull(settings);
        _telemetry = telemetry;
        _authorization = authorization;
        _unitOfWork = unitOfWork;
        _time = time;
        _logger = logger;
        _settings = settings.Value.Recording ?? new RecordingSettings();
    }

    public RecorderStatus Status
    {
        get
        {
            lock (_gate)
            {
                return _status;
            }
        }
    }

    /// <summary>Creates a session and starts recording into it. Returns the session id.</summary>
    public async Task<Guid> StartAsync(Guid vehicleId, FlightSessionSource source, CancellationToken cancellationToken)
    {
        var actor = await _authorization.RequireAsync(Permission.RecordFlightSessions, cancellationToken).ConfigureAwait(false);
        await _lifecycle.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            if (_active is not null)
            {
                throw new InvalidOperationException("A recording is already running. Stop it before starting another.");
            }

            var now = _time.GetUtcNow();
            var session = FlightSession.Start(Guid.NewGuid(), vehicleId, actor.UserId, source, now);
            await using (var uow = await _unitOfWork.BeginAsync(cancellationToken).ConfigureAwait(false))
            {
                _ = await uow.Vehicles.GetByIdAsync(vehicleId, cancellationToken).ConfigureAwait(false)
                    ?? throw new PersistenceException(PersistenceErrorKind.NotFound, "The vehicle profile does not exist.");
                await uow.FlightSessions.AddAsync(session, cancellationToken).ConfigureAwait(false);
                await uow.AuditEvents.AppendAsync(
                    AuditEvent.Create(Guid.NewGuid(), actor.UserId, FlightEventTypes.RecordingStarted, "flight_session", session.Id.ToString(), now, AuditDetails.Of(("source", source.ToString()))),
                    cancellationToken).ConfigureAwait(false);
                await uow.CommitAsync(cancellationToken).ConfigureAwait(false);
            }

            var subscription = await _telemetry.SubscribeAsync(_settings.QueueCapacity, cancellationToken).ConfigureAwait(false);
            var active = new Active(session, subscription, actor.UserId);
            lock (_gate)
            {
                _status = new RecorderStatus(RecorderState.Recording, session.Id, 0, 0, 0, 0, null, null);
            }

            active.Writer = Task.Run(() => WriteLoopAsync(active), CancellationToken.None);
            _active = active;
            LogStarted(_logger, session.Id);
            return session.Id;
        }
        finally
        {
            _lifecycle.Release();
        }
    }

    /// <summary>
    /// Stops recording: no new samples are taken, everything already queued is written (up to the
    /// configured flush time), and the session is marked Completed. Returns the final status.
    /// </summary>
    public async Task<RecorderStatus> StopAsync(CancellationToken cancellationToken)
    {
        var actor = await _authorization.RequireAsync(Permission.RecordFlightSessions, cancellationToken).ConfigureAwait(false);
        return await StopCoreAsync(actor.UserId, cancellationToken).ConfigureAwait(false);
    }

    public async ValueTask DisposeAsync()
    {
        Active? active;
        await _lifecycle.WaitAsync().ConfigureAwait(false);
        try
        {
            active = _active;
        }
        finally
        {
            _lifecycle.Release();
        }

        if (active is not null)
        {
            await StopCoreAsync(active.UserId, CancellationToken.None).ConfigureAwait(false);
        }

        _lifecycle.Dispose();
    }

    private async Task<RecorderStatus> StopCoreAsync(Guid userId, CancellationToken cancellationToken)
    {
        await _lifecycle.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            var active = _active;
            if (active is null)
            {
                return Status;
            }

            Update(s => s with { State = s.State == RecorderState.Failed ? RecorderState.Failed : RecorderState.Stopping });

            // Completing the subscription lets the writer drain what is queued and then finish.
            active.Subscription.Dispose();
            var timedOut = false;
            try
            {
                await active.Writer!.WaitAsync(TimeSpan.FromSeconds(_settings.StopFlushTimeoutSeconds), _time, cancellationToken).ConfigureAwait(false);
            }
            catch (TimeoutException)
            {
                timedOut = true;
                await active.Abort.CancelAsync().ConfigureAwait(false);
                await active.Writer!.ConfigureAwait(ConfigureAwaitOptions.SuppressThrowing);
            }

            if (!active.Failed)
            {
                // Anything still queued after a timed-out flush is lost, and counted as such.
                active.LostByWriter += active.Subscription.Reader.Count;
                await CompleteAsync(active, userId, timedOut).ConfigureAwait(false);
            }
            else if (!active.MarkedInterrupted)
            {
                await TryMarkInterruptedAsync(active).ConfigureAwait(false);
            }

            active.Abort.Dispose();
            _active = null;
            return Status;
        }
        finally
        {
            _lifecycle.Release();
        }
    }

    private async Task CompleteAsync(Active active, Guid userId, bool flushTimedOut)
    {
        var now = _time.GetUtcNow();
        await using var uow = await _unitOfWork.BeginAsync(CancellationToken.None).ConfigureAwait(false);
        var session = await uow.FlightSessions.GetByIdAsync(active.Session.Id, CancellationToken.None).ConfigureAwait(false)
            ?? throw new PersistenceException(PersistenceErrorKind.NotFound, "The flight session disappeared while recording.");
        session.Checkpoint(active.NextIndex, active.Dropped);
        session.Complete(now);
        await uow.FlightSessions.UpdateAsync(session, CancellationToken.None).ConfigureAwait(false);
        await uow.AuditEvents.AppendAsync(
            AuditEvent.Create(Guid.NewGuid(), userId, FlightEventTypes.RecordingStopped, "flight_session", session.Id.ToString(), now,
                AuditDetails.Of(("records", session.RecordCount), ("dropped", session.DroppedRecordCount), ("flushTimedOut", flushTimedOut))),
            CancellationToken.None).ConfigureAwait(false);
        await uow.CommitAsync(CancellationToken.None).ConfigureAwait(false);
        Update(s => s with { State = RecorderState.Idle, RecordsWritten = session.RecordCount, RecordsDropped = session.DroppedRecordCount });
        LogStopped(_logger, session.Id, session.RecordCount, session.DroppedRecordCount);
    }

    private static readonly TimeSpan MinimumLockShare = TimeSpan.FromMilliseconds(5);

    private async Task WriteLoopAsync(Active active)
    {
        var reader = active.Subscription.Reader;
        var batch = new List<FlightRecord>(_settings.BatchSize);
        var flushInterval = TimeSpan.FromMilliseconds(_settings.FlushIntervalMilliseconds);
        var abort = active.Abort.Token;
        try
        {
            while (await reader.WaitToReadAsync(abort).ConfigureAwait(false))
            {
                // Collect up to one batch, waiting at most one flush interval after the first sample.
                using (var window = CancellationTokenSource.CreateLinkedTokenSource(abort))
                {
                    window.CancelAfter(flushInterval);
                    while (batch.Count < _settings.BatchSize)
                    {
                        while (batch.Count < _settings.BatchSize && reader.TryRead(out var sample))
                        {
                            batch.Add(new FlightRecord(active.Session.Id, active.NextIndex + batch.Count, sample));
                        }

                        if (batch.Count >= _settings.BatchSize)
                        {
                            break;
                        }

                        try
                        {
                            if (!await reader.WaitToReadAsync(window.Token).ConfigureAwait(false))
                            {
                                break;
                            }
                        }
                        catch (OperationCanceledException) when (!abort.IsCancellationRequested)
                        {
                            break; // flush interval reached
                        }
                    }
                }

                var started = _time.GetTimestamp();
                if (!await WriteBatchAsync(active, batch, abort).ConfigureAwait(false))
                {
                    return;
                }

                batch.Clear();

                // Share the write lock. On a slow disk with a backlog the writer would otherwise
                // take the lock again at once after every commit, and SQLite's busy wait gives
                // other connections (sign-in checks, the stop request, mission edits) no fair
                // turn. Pausing for as long as the last batch took keeps the writer to about
                // half of the lock time; on a fast disk the pause is a few milliseconds.
                var held = _time.GetElapsedTime(started);
                if (held > MinimumLockShare && reader.Count > 0 && !abort.IsCancellationRequested)
                {
                    await Task.Delay(held < flushInterval ? held : flushInterval, _time, abort).ConfigureAwait(false);
                }
            }
        }
        catch (OperationCanceledException) when (abort.IsCancellationRequested)
        {
            // Flush time ran out during stop; what was not written is counted by StopAsync.
            active.LostByWriter += batch.Count;
        }
    }

    /// <summary>Writes one batch and its checkpoint. Returns false when recording had to stop.</summary>
    private async Task<bool> WriteBatchAsync(Active active, List<FlightRecord> batch, CancellationToken abort)
    {
        for (var attempt = 0; ; attempt++)
        {
            try
            {
                var now = _time.GetUtcNow();
                await using var uow = await _unitOfWork.BeginAsync(abort).ConfigureAwait(false);
                await uow.FlightRecords.AppendAsync(batch, abort).ConfigureAwait(false);
                active.Session.Checkpoint(active.NextIndex + batch.Count, active.Dropped);
                await uow.FlightSessions.UpdateAsync(active.Session, abort).ConfigureAwait(false);
                await uow.CommitAsync(abort).ConfigureAwait(false);

                active.NextIndex += batch.Count;
                var dropped = active.Dropped;
                if (dropped > active.ReportedDrops)
                {
                    // Blueprint 12: never drop silently.
                    LogDropped(_logger, active.Session.Id, dropped - active.ReportedDrops);
                    active.ReportedDrops = dropped;
                }

                Update(s => s with { RecordsWritten = active.NextIndex, RecordsDropped = dropped, Batches = s.Batches + 1, LastCheckpointUtc = now });
                return true;
            }
            catch (PersistenceException ex) when (ex.Kind == PersistenceErrorKind.Busy && attempt < _settings.BusyRetries)
            {
                Update(s => s with { BusyRetries = s.BusyRetries + 1 });
                await Task.Delay(TimeSpan.FromMilliseconds(200 * (1 << attempt)), _time, abort).ConfigureAwait(false);
            }
            catch (PersistenceException ex)
            {
                await FailAsync(active, batch.Count, ex).ConfigureAwait(false);
                return false;
            }
        }
    }

    private async Task FailAsync(Active active, int unwritten, PersistenceException error)
    {
        active.Failed = true;
        var reason = error.Kind == PersistenceErrorKind.StorageFull ? StorageFullReason : WriteFailedReason;
        var message = error.Kind == PersistenceErrorKind.StorageFull
            ? "Recording stopped: the disk is full. Records written before this point are kept."
            : $"Recording stopped: the database could not be written ({error.Kind}). Records written before this point are kept.";

        // Stop taking samples; whatever is queued or unwritten is lost and counted.
        active.Subscription.Dispose();
        active.LostByWriter += unwritten + active.Subscription.Reader.Count;
        LogFailed(_logger, error, active.Session.Id, reason);
        Update(s => s with { State = RecorderState.Failed, RecordsDropped = active.Dropped, LastError = message });
        active.FailureReason = reason;
        await TryMarkInterruptedAsync(active).ConfigureAwait(false);
    }

    /// <summary>
    /// Saves the Interrupted status and its reason. On a full disk this can fail too; Stop tries
    /// again (the user may have freed space by then), and otherwise the startup recovery scan
    /// marks the session and checks its records.
    /// </summary>
    private async Task TryMarkInterruptedAsync(Active active)
    {
        var reason = active.FailureReason ?? WriteFailedReason;
        try
        {
            var now = _time.GetUtcNow();
            await using var uow = await _unitOfWork.BeginAsync(CancellationToken.None).ConfigureAwait(false);
            var session = await uow.FlightSessions.GetByIdAsync(active.Session.Id, CancellationToken.None).ConfigureAwait(false);
            if (session is { Status: FlightSessionStatus.Recording })
            {
                session.Checkpoint(Math.Max(session.RecordCount, active.NextIndex), Math.Max(session.DroppedRecordCount, active.Dropped));
                session.MarkInterrupted(now, reason);
                await uow.FlightSessions.UpdateAsync(session, CancellationToken.None).ConfigureAwait(false);
                await uow.AuditEvents.AppendAsync(
                    AuditEvent.Create(Guid.NewGuid(), active.UserId, FlightEventTypes.RecordingFailed, "flight_session", session.Id.ToString(), now, AuditDetails.Of(("reason", reason))),
                    CancellationToken.None).ConfigureAwait(false);
                await uow.CommitAsync(CancellationToken.None).ConfigureAwait(false);
            }

            active.MarkedInterrupted = true;
        }
        catch (PersistenceException ex)
        {
            // The disk may still be full. The session stays "Recording" until Stop or the startup
            // recovery scan marks it.
            LogCouldNotMarkInterrupted(_logger, ex, active.Session.Id);
        }
    }

    private void Update(Func<RecorderStatus, RecorderStatus> change)
    {
        lock (_gate)
        {
            _status = change(_status);
        }
    }

    [LoggerMessage(EventId = 4001, Level = LogLevel.Information, Message = "Flight recording started for session {SessionId}")]
    private static partial void LogStarted(ILogger logger, Guid sessionId);

    [LoggerMessage(EventId = 4002, Level = LogLevel.Information, Message = "Flight recording stopped for session {SessionId}: {Records} records, {Dropped} dropped")]
    private static partial void LogStopped(ILogger logger, Guid sessionId, long records, long dropped);

    [LoggerMessage(EventId = 4003, Level = LogLevel.Warning, Message = "Recorder queue full for session {SessionId}: {Count} samples dropped; the session is marked as having gaps")]
    private static partial void LogDropped(ILogger logger, Guid sessionId, long count);

    [LoggerMessage(EventId = 4004, Level = LogLevel.Error, Message = "Flight recording failed for session {SessionId} ({Reason})")]
    private static partial void LogFailed(ILogger logger, Exception exception, Guid sessionId, string reason);

    [LoggerMessage(EventId = 4005, Level = LogLevel.Error, Message = "Could not mark session {SessionId} interrupted; startup recovery will do it")]
    private static partial void LogCouldNotMarkInterrupted(ILogger logger, Exception exception, Guid sessionId);

    private sealed class Active(FlightSession session, TelemetrySubscription subscription, Guid userId)
    {
        public FlightSession Session { get; } = session;

        public TelemetrySubscription Subscription { get; } = subscription;

        public Guid UserId { get; } = userId;

        public CancellationTokenSource Abort { get; } = new();

        public Task? Writer { get; set; }

        public long NextIndex { get; set; }

        public long LostByWriter { get; set; }

        public long ReportedDrops { get; set; }

        public bool Failed { get; set; }

        public string? FailureReason { get; set; }

        public bool MarkedInterrupted { get; set; }

        public long Dropped => Subscription.Dropped + LostByWriter;
    }
}

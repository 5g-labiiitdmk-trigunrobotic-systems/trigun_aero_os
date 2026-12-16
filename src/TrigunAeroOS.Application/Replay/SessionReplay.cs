using System.Threading.Channels;
using Microsoft.Extensions.Options;
using TrigunAeroOS.Application.Abstractions.Persistence;
using TrigunAeroOS.Application.FlightLogs;
using TrigunAeroOS.Application.Security;
using TrigunAeroOS.Application.Settings;
using TrigunAeroOS.Application.Telemetry;
using TrigunAeroOS.Domain.Audit;
using TrigunAeroOS.Domain.FlightSessions;
using TrigunAeroOS.Domain.Security;
using TrigunAeroOS.Domain.Telemetry;

namespace TrigunAeroOS.Application.Replay;

public enum ReplayState
{
    Ready,
    Playing,
    Paused,
    Finished,
}

/// <summary>
/// One replayed record. Everything a replay publishes is wrapped in this type, so replayed data can
/// never be mistaken for live vehicle state (blueprint 7.7 step 7).
/// </summary>
public sealed record ReplayFrame(Guid SessionId, long Index, DateTimeOffset RecordedAtUtc, TelemetrySample Sample)
{
#pragma warning disable CA1822 // An instance property so views and logs can read it from any frame.
    public bool IsReplay => true;
#pragma warning restore CA1822
}

/// <summary>
/// Opens recorded sessions for analysis-only replay (LOG-007, blueprint 7.7). It depends only on
/// stored records: it has no access to any telemetry transport or connection, so a replay cannot
/// send anything to a vehicle. An architecture test keeps it that way.
/// </summary>
public sealed class SessionReplayService(IUnitOfWorkFactory unitOfWorkFactory, AuthorizationService authorization, IOptions<AppSettings> settings, TimeProvider timeProvider)
{
    public async Task<SessionReplay> OpenAsync(Guid sessionId, CancellationToken cancellationToken)
    {
        var actor = await authorization.RequireAsync(Permission.ViewFlightSessions, cancellationToken).ConfigureAwait(false);
        await using var uow = await unitOfWorkFactory.BeginAsync(cancellationToken).ConfigureAwait(false);
        var session = await uow.FlightSessions.GetByIdAsync(sessionId, cancellationToken).ConfigureAwait(false)
            ?? throw new PersistenceException(PersistenceErrorKind.NotFound, "The flight session does not exist.");
        if (session.Status == FlightSessionStatus.Recording)
        {
            throw new InvalidOperationException("A session that is still recording cannot be replayed.");
        }

        await uow.AuditEvents.AppendAsync(
            AuditEvent.Create(Guid.NewGuid(), actor.UserId, FlightEventTypes.ReplayOpened, "flight_session", sessionId.ToString(), timeProvider.GetUtcNow()),
            cancellationToken).ConfigureAwait(false);
        await uow.CommitAsync(cancellationToken).ConfigureAwait(false);
        var telemetry = settings.Value.Telemetry ?? new TelemetrySettings();
        return new SessionReplay(session, unitOfWorkFactory, timeProvider, TimeSpan.FromMilliseconds(telemetry.StaleAfterMilliseconds), telemetry.SubscriberQueueCapacity);
    }
}

/// <summary>
/// A replay in progress (blueprint 7.7): records are read in order of sender time (receive time
/// when the sender gave none) with the record index as a stable tie-break, paced by a replay clock
/// at the chosen speed, and published to read-only subscribers. Long silent gaps are shortened to
/// <see cref="MaxGap"/> so a replay does not sit idle. Pause, resume and speed can change while
/// playing. Freshness in <see cref="Telemetry"/> is measured in recorded time, not wall time.
/// </summary>
public sealed class SessionReplay : IAsyncDisposable
{
    public const double MinSpeed = 0.1;
    public const double MaxSpeed = 64;
    public static readonly TimeSpan MaxGap = TimeSpan.FromSeconds(5);
    private const int PageSize = 1_000;

    private readonly IUnitOfWorkFactory _unitOfWork;
    private readonly TimeProvider _time;
    private readonly ReplayClock _clock = new();
    private readonly Channel<ReplayFrame> _frames;
    private readonly Lock _gate = new();
    private readonly CancellationTokenSource _stop = new();
    private TaskCompletionSource _resumed = NewGate(open: true);
    private double _speed = 1;
    private ReplayState _state = ReplayState.Ready;
    private long _published;

    internal SessionReplay(FlightSession session, IUnitOfWorkFactory unitOfWork, TimeProvider time, TimeSpan staleAfter, int queueCapacity)
    {
        Session = session;
        _unitOfWork = unitOfWork;
        _time = time;
        Telemetry = new TelemetryState(_clock, _ => staleAfter);
        // Replay reads from the database, so unlike live telemetry it can simply wait for a slow
        // reader instead of dropping frames (Phase 7 defect D-2: at high speed it skipped most).
        _frames = Channel.CreateBounded<ReplayFrame>(
            new BoundedChannelOptions(queueCapacity) { FullMode = BoundedChannelFullMode.Wait, SingleWriter = true });
    }

    public FlightSession Session { get; }

    /// <summary>Latest replayed values. Separate from live telemetry by construction.</summary>
    public TelemetryState Telemetry { get; }

    public ChannelReader<ReplayFrame> Frames => _frames.Reader;

    /// <summary>Recorded time the replay has reached.</summary>
    public DateTimeOffset? Position => _clock.Position;

    public long Published => Interlocked.Read(ref _published);

    public ReplayState State
    {
        get
        {
            lock (_gate)
            {
                return _state;
            }
        }
    }

    public double Speed
    {
        get
        {
            lock (_gate)
            {
                return _speed;
            }
        }

        set
        {
            if (!double.IsFinite(value) || value < MinSpeed || value > MaxSpeed)
            {
                throw new ArgumentOutOfRangeException(nameof(value), $"Speed must be between {MinSpeed} and {MaxSpeed}.");
            }

            lock (_gate)
            {
                _speed = value;
            }
        }
    }

    public void Pause()
    {
        lock (_gate)
        {
            if (_state == ReplayState.Playing)
            {
                _state = ReplayState.Paused;
                _resumed = NewGate(open: false);
            }
        }
    }

    public void Resume()
    {
        lock (_gate)
        {
            if (_state == ReplayState.Paused)
            {
                _state = ReplayState.Playing;
                _resumed.TrySetResult();
            }
        }
    }

    /// <summary>Plays to the end (or until cancelled or disposed), then completes <see cref="Frames"/>.</summary>
    public async Task RunAsync(CancellationToken cancellationToken)
    {
        lock (_gate)
        {
            if (_state != ReplayState.Ready)
            {
                throw new InvalidOperationException("This replay has already been started.");
            }

            _state = ReplayState.Playing;
        }

        using var linked = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken, _stop.Token);
        var token = linked.Token;
        try
        {
            ReplayCursor? cursor = null;
            DateTimeOffset? previous = null;
            while (true)
            {
                IReadOnlyList<FlightRecord> page;
                await using (var uow = await _unitOfWork.BeginAsync(token).ConfigureAwait(false))
                {
                    page = await uow.FlightRecords.ReadForReplayAsync(Session.Id, cursor, PageSize, token).ConfigureAwait(false);
                }

                foreach (var record in page)
                {
                    var at = record.Sample.SourceTimestampUtc ?? record.Sample.ReceivedAtUtc;
                    if (previous is { } prev && at > prev)
                    {
                        await WaitAsync(at - prev > MaxGap ? MaxGap : at - prev, token).ConfigureAwait(false);
                    }

                    await WaitWhilePausedAsync(token).ConfigureAwait(false);
                    _clock.MoveTo(at);
                    previous = at;

                    var sample = record.Sample;
                    Telemetry.Apply(sample, new TelemetryCheck(new Dictionary<TelemetryField, TelemetryRejection>(), null));
                    await _frames.Writer.WriteAsync(new ReplayFrame(Session.Id, record.Index, at, sample), token).ConfigureAwait(false);
                    Interlocked.Increment(ref _published);
                    cursor = new ReplayCursor(at, record.Index);
                }

                if (page.Count < PageSize)
                {
                    break;
                }
            }
        }
        finally
        {
            lock (_gate)
            {
                _state = ReplayState.Finished;
            }

            _frames.Writer.TryComplete();
        }
    }

    public async ValueTask DisposeAsync()
    {
        await _stop.CancelAsync().ConfigureAwait(false);
        lock (_gate)
        {
            _resumed.TrySetResult();
        }

        _frames.Writer.TryComplete();
        _stop.Dispose();
    }

    private static TaskCompletionSource NewGate(bool open)
    {
        var gate = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        if (open)
        {
            gate.SetResult();
        }

        return gate;
    }

    private Task WaitAsync(TimeSpan recorded, CancellationToken token)
    {
        var wall = recorded / Speed;
        return wall <= TimeSpan.Zero ? Task.CompletedTask : Task.Delay(wall, _time, token);
    }

    private async Task WaitWhilePausedAsync(CancellationToken token)
    {
        Task gate;
        lock (_gate)
        {
            gate = _resumed.Task;
        }

        await gate.WaitAsync(token).ConfigureAwait(false);
        token.ThrowIfCancellationRequested();
    }

    /// <summary>A clock that reads the replay position, so data ages in recorded time.</summary>
    private sealed class ReplayClock : TimeProvider
    {
        private long _ticks;

        public DateTimeOffset? Position { get; private set; }

        public override long TimestampFrequency => TimeSpan.TicksPerSecond;

        public void MoveTo(DateTimeOffset position)
        {
            Position = position;
            Interlocked.Exchange(ref _ticks, position.UtcTicks);
        }

        public override long GetTimestamp() => Interlocked.Read(ref _ticks);

        public override DateTimeOffset GetUtcNow() => Position ?? DateTimeOffset.UnixEpoch;
    }
}

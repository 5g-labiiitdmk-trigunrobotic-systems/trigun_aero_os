using System.Threading.Channels;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using TrigunAeroOS.Application.Abstractions.Persistence;
using TrigunAeroOS.Application.Abstractions.Telemetry;
using TrigunAeroOS.Application.Security;
using TrigunAeroOS.Application.Settings;
using TrigunAeroOS.Domain.Audit;
using TrigunAeroOS.Domain.Connections;
using TrigunAeroOS.Domain.Security;
using TrigunAeroOS.Domain.Telemetry;

namespace TrigunAeroOS.Application.Telemetry;

/// <summary>A live feed of accepted samples. Dispose to stop receiving.</summary>
public sealed class TelemetrySubscription : IDisposable
{
    private readonly Action _unsubscribe;
    private long _dropped;

    internal TelemetrySubscription(Func<TelemetrySubscription, (ChannelReader<TelemetrySample> Reader, Action Unsubscribe)> create)
    {
        (Reader, _unsubscribe) = create(this);
    }

    /// <summary>Samples received after validation: rejected fields are already removed and listed in <see cref="TelemetrySample.RejectedFields"/>.</summary>
    public ChannelReader<TelemetrySample> Reader { get; }

    /// <summary>Samples this subscriber lost because its queue was full.</summary>
    public long Dropped => Interlocked.Read(ref _dropped);

    public void Dispose() => _unsubscribe();

    internal void CountDrop() => Interlocked.Increment(ref _dropped);
}

/// <summary>
/// Runs one telemetry connection (blueprint 7.1 and 7.2, VEH-004, VEH-005): opens the transport,
/// decodes frames into normalised samples, checks them, keeps the latest state with freshness,
/// and fans samples out to bounded subscriber queues. Connection state and telemetry health are
/// reported separately (TEL-005). It only ever receives; there is no command path.
/// </summary>
public sealed partial class TelemetryConnectionManager : IAsyncDisposable
{
    /// <summary>Consecutive read timeouts after which the link counts as lost.</summary>
    private const int TimeoutsBeforeLinkLost = 3;

    private readonly ITelemetryChannelFactory _channels;
    private readonly AuthorizationService _authorization;
    private readonly IUnitOfWorkFactory _unitOfWork;
    private readonly TimeProvider _time;
    private readonly ILogger<TelemetryConnectionManager> _logger;
    private readonly TelemetrySettings _settings;
    private readonly Lock _gate = new();
    private readonly List<Channel<TelemetrySample>> _subscribers = [];
    private readonly Dictionary<string, int> _lastSequence = new(StringComparer.Ordinal);
    private ConnectionState _state = ConnectionState.Disconnected;
    private CancellationTokenSource? _stop;
    private Task? _loop;
    private TaskCompletionSource<ConnectionState>? _firstOutcome;

    public TelemetryConnectionManager(
        ITelemetryChannelFactory channels,
        AuthorizationService authorization,
        IUnitOfWorkFactory unitOfWork,
        IOptions<AppSettings> settings,
        TimeProvider time,
        ILogger<TelemetryConnectionManager> logger)
    {
        ArgumentNullException.ThrowIfNull(settings);
        _channels = channels;
        _authorization = authorization;
        _unitOfWork = unitOfWork;
        _time = time;
        _logger = logger;
        _settings = settings.Value.Telemetry ?? new TelemetrySettings();
        Telemetry = new TelemetryState(time, StaleAfter);
        ReconnectPolicy = new ReconnectPolicy(_settings.MaxReconnectAttempts, TimeSpan.FromMilliseconds(500), TimeSpan.FromSeconds(30));
    }

    public event EventHandler<ConnectionState>? StateChanged;

    public ConnectionState State
    {
        get
        {
            lock (_gate)
            {
                return _state;
            }
        }
    }

    /// <summary>The source being connected or connected now; null when disconnected.</summary>
    public TransportProfile? CurrentProfile { get; private set; }

    /// <summary>The vehicle the protocol reported on the current link, for example "MAVLink system 1". Null until the first sample.</summary>
    public string? CurrentSourceId { get; private set; }

    /// <summary>Last transport problem, in words safe to show (no paths or payloads).</summary>
    public string? LastError { get; private set; }

    public TelemetryDiagnostics Diagnostics { get; } = new();

    public TelemetryState Telemetry { get; }

    public ReconnectPolicy ReconnectPolicy { get; init; }

    /// <summary>Source of jitter for reconnect delays; replaceable in tests.</summary>
    public Func<double> Jitter { get; init; } = Random.Shared.NextDouble;

    public TelemetrySnapshot Snapshot() => Telemetry.Snapshot();

    /// <summary>
    /// Opens a source and returns once the first attempt has connected or failed. Later link losses
    /// are retried in the background with backoff; watch <see cref="StateChanged"/>.
    /// </summary>
    public async Task<ConnectionState> ConnectAsync(TransportProfile profile, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(profile);
        var actor = await _authorization.RequireAsync(Permission.ConnectTelemetrySources, cancellationToken).ConfigureAwait(false);
        if (!(_settings.AllowedTransports ?? []).Contains(profile.Kind.ToString(), StringComparer.OrdinalIgnoreCase))
        {
            throw new AuthorizationDeniedException(DenialReason.RuleViolation, Permission.ConnectTelemetrySources, $"The {profile.Kind} transport is not enabled in this installation's settings.");
        }

        Task<ConnectionState> first;
        lock (_gate)
        {
            if (_state is not (ConnectionState.Disconnected or ConnectionState.Faulted))
            {
                throw new InvalidOperationException("Disconnect the current source first.");
            }

            MoveTo(ConnectionState.Connecting);
            _stop = new CancellationTokenSource();
            _firstOutcome = new TaskCompletionSource<ConnectionState>(TaskCreationOptions.RunContinuationsAsynchronously);
            first = _firstOutcome.Task;
            LastError = null;
            CurrentProfile = profile;
            CurrentSourceId = null;
            Telemetry.Reset();
            _lastSequence.Clear();
            _loop = Task.Run(() => RunAsync(profile, _stop.Token), CancellationToken.None);
        }

        await AuditAsync(actor.UserId, "telemetry.source_opened", profile.Kind.ToString(), cancellationToken).ConfigureAwait(false);
        return await first.WaitAsync(cancellationToken).ConfigureAwait(false);
    }

    public async Task DisconnectAsync(CancellationToken cancellationToken)
    {
        Task? loop;
        lock (_gate)
        {
            if (_state == ConnectionState.Disconnected)
            {
                return;
            }

            if (_state != ConnectionState.Faulted)
            {
                MoveTo(ConnectionState.Disconnecting);
            }

            _stop?.Cancel();
            loop = _loop;
        }

        if (loop is not null)
        {
            await loop.WaitAsync(cancellationToken).ConfigureAwait(false);
        }

        lock (_gate)
        {
            MoveTo(ConnectionState.Disconnected);
            _stop?.Dispose();
            _stop = null;
            _loop = null;
            CurrentProfile = null;
            CurrentSourceId = null;
        }

        Telemetry.Reset();
    }

    /// <summary>Receives accepted samples. A slow reader loses the oldest ones, which are counted.</summary>
    public async Task<TelemetrySubscription> SubscribeAsync(CancellationToken cancellationToken) =>
        await SubscribeAsync(_settings.SubscriberQueueCapacity, cancellationToken).ConfigureAwait(false);

    /// <summary>Subscribes with a queue of the given size, for consumers such as the recorder that size their own buffer.</summary>
    public async Task<TelemetrySubscription> SubscribeAsync(int queueCapacity, CancellationToken cancellationToken)
    {
        ArgumentOutOfRangeException.ThrowIfLessThan(queueCapacity, 1);
        await _authorization.RequireAsync(Permission.ViewVehicles, cancellationToken).ConfigureAwait(false);
        return new TelemetrySubscription(subscription =>
        {
            var channel = Channel.CreateBounded<TelemetrySample>(
                new BoundedChannelOptions(queueCapacity) { FullMode = BoundedChannelFullMode.DropOldest, SingleReader = true, SingleWriter = true },
                _ =>
                {
                    Diagnostics.SubscriberDrop();
                    subscription.CountDrop();
                });
            lock (_gate)
            {
                _subscribers.Add(channel);
            }

            return (channel.Reader, () =>
            {
                lock (_gate)
                {
                    _subscribers.Remove(channel);
                }

                channel.Writer.TryComplete();
            }
            );
        });
    }

    public async ValueTask DisposeAsync() => await DisconnectAsync(CancellationToken.None).ConfigureAwait(false);

    private TimeSpan StaleAfter(TelemetryField field) =>
        TimeSpan.FromMilliseconds(_settings.StaleAfterMillisecondsByField?.TryGetValue(field.ToString(), out var ms) == true ? ms : _settings.StaleAfterMilliseconds);

    private async Task RunAsync(TransportProfile profile, CancellationToken stop)
    {
        var attempt = 0;
        try
        {
            while (!stop.IsCancellationRequested)
            {
                var outcome = await RunOnceAsync(profile, stop).ConfigureAwait(false);
                if (stop.IsCancellationRequested)
                {
                    return;
                }

                if (outcome == LinkOutcome.EndOfStream)
                {
                    lock (_gate)
                    {
                        MoveTo(ConnectionState.Disconnecting);
                        MoveTo(ConnectionState.Disconnected);
                    }

                    _firstOutcome?.TrySetResult(ConnectionState.Disconnected);
                    return;
                }

                if (outcome == LinkOutcome.Faulted)
                {
                    return;
                }

                if (outcome == LinkOutcome.Lost)
                {
                    // The link worked before it dropped, so the retry budget starts again.
                    attempt = 0;
                }

                // Lost or failed to open: never silently carry on with old data (blueprint 11.2).
                Telemetry.Reset();
                attempt++;
                if (attempt > ReconnectPolicy.MaxAttempts)
                {
                    lock (_gate)
                    {
                        MoveTo(ConnectionState.Faulted);
                    }

                    LogFaulted(_logger, attempt - 1);
                    _firstOutcome?.TrySetResult(ConnectionState.Faulted);
                    return;
                }

                lock (_gate)
                {
                    MoveTo(ConnectionState.Connecting);
                }

                Diagnostics.Reconnect();
                await Task.Delay(ReconnectPolicy.DelayFor(attempt, Jitter()), _time, stop).ConfigureAwait(false);
            }
        }
        catch (OperationCanceledException) when (stop.IsCancellationRequested)
        {
            // Disconnect requested.
        }
#pragma warning disable CA1031 // A buggy transport or decoder must end in Faulted, not leave the link looking alive.
        catch (Exception ex) when (!stop.IsCancellationRequested)
#pragma warning restore CA1031
        {
            LastError = $"Telemetry source failed unexpectedly: {ex.Message}";
            LogUnexpected(_logger, ex);
            Telemetry.Reset();
            lock (_gate)
            {
                if (ConnectionTransitions.IsAllowed(_state, ConnectionState.Faulted))
                {
                    MoveTo(ConnectionState.Faulted);
                }
            }

            _firstOutcome?.TrySetResult(ConnectionState.Faulted);
        }
        finally
        {
            _firstOutcome?.TrySetResult(State);
        }
    }

    /// <summary>One open-read-close cycle. Returns why it ended.</summary>
    private async Task<LinkOutcome> RunOnceAsync(TransportProfile profile, CancellationToken stop)
    {
        TelemetryChannel channel;
        try
        {
            channel = _channels.Create(profile);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ArgumentException or InvalidOperationException)
        {
            // Configuration-type problems will not fix themselves: fault straight away.
            LastError = ex.Message;
            lock (_gate)
            {
                MoveTo(ConnectionState.Faulted);
            }

            _firstOutcome?.TrySetResult(ConnectionState.Faulted);
            return LinkOutcome.Faulted;
        }

        await using (channel.Transport.ConfigureAwait(false))
        {
            try
            {
                await channel.Transport.OpenAsync(stop).ConfigureAwait(false);
            }
            catch (IOException ex)
            {
                LastError = $"Could not open {channel.Transport.Description}: {ex.Message}";
                LogLinkLost(_logger, channel.Transport.Description);
                return LinkOutcome.FailedToOpen;
            }

            lock (_gate)
            {
                MoveTo(ConnectionState.Connected);
            }

            _firstOutcome?.TrySetResult(ConnectionState.Connected);
            Telemetry.Reset();
            _lastSequence.Clear();

            var outcome = await PumpAsync(channel, stop).ConfigureAwait(false);
            if (outcome == LinkOutcome.Lost)
            {
                LogLinkLost(_logger, channel.Transport.Description);
            }

            return outcome;
        }
    }

    private async Task<LinkOutcome> PumpAsync(TelemetryChannel channel, CancellationToken stop)
    {
        var decoder = channel.Decoder;
        var buffer = new byte[decoder.MaxFrameLength * 4];
        var filled = 0;
        var timeouts = 0;
        var events = new List<DecodeEvent>();
        var readTimeout = TimeSpan.FromMilliseconds(_settings.ReadTimeoutMilliseconds);

        while (true)
        {
            int read;
            using (var timeout = new CancellationTokenSource(readTimeout, _time))
            using (var linked = CancellationTokenSource.CreateLinkedTokenSource(stop, timeout.Token))
            {
                try
                {
                    read = await channel.Transport.ReadAsync(buffer.AsMemory(filled), linked.Token).ConfigureAwait(false);
                }
                catch (OperationCanceledException) when (!stop.IsCancellationRequested)
                {
                    Diagnostics.ReadTimeout();
                    timeouts++;
                    lock (_gate)
                    {
                        if (_state == ConnectionState.Connected)
                        {
                            MoveTo(ConnectionState.Degraded);
                        }
                    }

                    if (timeouts >= TimeoutsBeforeLinkLost)
                    {
                        LastError = "No data received for too long.";
                        return LinkOutcome.Lost;
                    }

                    continue;
                }
                catch (IOException ex)
                {
                    LastError = ex.Message;
                    return LinkOutcome.Lost;
                }
            }

            if (read == 0)
            {
                return LinkOutcome.EndOfStream;
            }

            timeouts = 0;
            Diagnostics.AddBytes(read);
            filled += read;

            events.Clear();
            var consumed = decoder.Decode(buffer.AsSpan(0, filled), _time.GetUtcNow(), events);
            if (consumed == 0 && filled == buffer.Length)
            {
                // A decoder must always make progress on a full buffer; if one does not, drop the bytes rather than stall.
                Diagnostics.BufferOverflow();
                consumed = filled;
            }

            buffer.AsSpan(consumed, filled - consumed).CopyTo(buffer);
            filled -= consumed;

            var accepted = false;
            foreach (var e in events)
            {
                if (e.Problem is { } problem)
                {
                    Diagnostics.Problem(problem);
                }
                else if (e.Sample is { } sample)
                {
                    accepted |= Accept(sample, decoder.SequenceModulo, channel.HistoricalTimestamps);
                }
            }

            if (accepted)
            {
                lock (_gate)
                {
                    if (_state == ConnectionState.Degraded)
                    {
                        MoveTo(ConnectionState.Connected);
                    }
                }
            }
        }
    }

    private bool Accept(TelemetrySample sample, int sequenceModulo, bool historicalTimestamps)
    {
        Diagnostics.Sample();
        if (sequenceModulo > 0 && sample.Sequence is { } sequence)
        {
            var key = sample.SourceId ?? string.Empty;
            if (_lastSequence.TryGetValue(key, out var last))
            {
                var delta = ((sequence - last) % sequenceModulo + sequenceModulo) % sequenceModulo;
                if (delta == 0 || delta > sequenceModulo / 2)
                {
                    Diagnostics.DuplicateOrOutOfOrder();
                    return false;
                }

                if (delta > 1)
                {
                    Diagnostics.SequenceGap(delta - 1);
                }
            }

            _lastSequence[key] = sequence;
        }

        var staleAfter = StaleAfter(TelemetryField.Heartbeat);
        var check = TelemetrySampleValidator.Check(
            historicalTimestamps ? sample with { SourceTimestampUtc = null } : sample,
            maxClockSkew: staleAfter,
            maxSourceAge: staleAfter);
        if (check.TimestampProblem == TelemetryRejection.TimestampTooOld)
        {
            // Already stale on arrival: showing it would present old data as current.
            Diagnostics.StaleTimestamp();
            return false;
        }

        if (check.TimestampProblem == TelemetryRejection.TimestampInFuture)
        {
            Diagnostics.FutureTimestamp();
            return false;
        }

        if (check.InvalidFields.Count > 0)
        {
            Diagnostics.InvalidFields(check.InvalidFields.Count);
        }

        CurrentSourceId = sample.SourceId;
        Telemetry.Apply(sample, check);
        var published = sample.WithoutFields(check.InvalidFields.Keys);

        Channel<TelemetrySample>[] subscribers;
        lock (_gate)
        {
            subscribers = [.. _subscribers];
        }

        foreach (var subscriber in subscribers)
        {
            subscriber.Writer.TryWrite(published);
        }

        return check.InvalidFields.Count < sample.PresentFields().Count();
    }

    private void MoveTo(ConnectionState next)
    {
        if (_state == next)
        {
            return;
        }

        ConnectionTransitions.Ensure(_state, next);
        _state = next;
        StateChanged?.Invoke(this, next);
    }

    private async Task AuditAsync(Guid userId, string eventType, string transport, CancellationToken cancellationToken)
    {
        await using var uow = await _unitOfWork.BeginAsync(cancellationToken).ConfigureAwait(false);
        await uow.AuditEvents.AppendAsync(
            AuditEvent.Create(Guid.NewGuid(), userId, eventType, "telemetry_source", null, _time.GetUtcNow(), AuditDetails.Of(("transport", transport))),
            cancellationToken).ConfigureAwait(false);
        await uow.CommitAsync(cancellationToken).ConfigureAwait(false);
    }

    [LoggerMessage(EventId = 3001, Level = LogLevel.Warning, Message = "Telemetry link lost on {Transport}; will retry")]
    private static partial void LogLinkLost(ILogger logger, string transport);

    [LoggerMessage(EventId = 3002, Level = LogLevel.Error, Message = "Telemetry source faulted after {Attempts} reconnect attempts")]
    private static partial void LogFaulted(ILogger logger, int attempts);

    [LoggerMessage(EventId = 3003, Level = LogLevel.Error, Message = "Telemetry source failed unexpectedly")]
    private static partial void LogUnexpected(ILogger logger, Exception exception);

    private enum LinkOutcome
    {
        FailedToOpen,

        /// <summary>Was connected, then the link dropped or went silent.</summary>
        Lost,
        EndOfStream,

        /// <summary>A problem that retrying cannot fix, such as a disallowed or missing file.</summary>
        Faulted,
    }
}

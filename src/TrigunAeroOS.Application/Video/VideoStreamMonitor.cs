using System.Threading.Channels;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using TrigunAeroOS.Application.Abstractions.Persistence;
using TrigunAeroOS.Application.Abstractions.Video;
using TrigunAeroOS.Application.FlightLogs;
using TrigunAeroOS.Application.Security;
using TrigunAeroOS.Application.Settings;
using TrigunAeroOS.Domain.Audit;
using TrigunAeroOS.Domain.Connections;
using TrigunAeroOS.Domain.Security;

namespace TrigunAeroOS.Application.Video;

public enum VideoStreamState
{
    Disconnected,
    Connecting,
    Streaming,

    /// <summary>Connected, but no frame for longer than the stall limit.</summary>
    Stalled,

    /// <summary>Gave up after the reconnect attempts ran out, or could not open at all.</summary>
    Faulted,
}

/// <summary>Stream health for display and diagnostics (VID-002).</summary>
public sealed record VideoHealth(
    VideoStreamState State,
    string? Provider,
    long FramesReceived,
    long FramesDropped,
    long DecodeErrors,
    long Stalls,
    long Reconnects,
    double FramesPerSecond,
    TimeSpan? LastFrameAge,
    string? LastError);

/// <summary>Whether video recording started, and if not, why.</summary>
public sealed record VideoRecordingDecision(bool Allowed, string Reason);

/// <summary>
/// Runs one video stream (blueprint 7.8): opens it through a provider, reads frames off the UI
/// thread into a small bounded queue (oldest dropped and counted), tracks frame rate and age,
/// reports stalls, skips undecodable frames, and reconnects with backoff after the stream is lost
/// (VID-005). Nothing here can control a camera or gimbal.
/// </summary>
public sealed partial class VideoStreamMonitor : IAsyncDisposable
{
    private const int StallsBeforeLost = 3;

    private readonly Dictionary<string, IVideoProvider> _providers;
    private readonly AuthorizationService _authorization;
    private readonly IUnitOfWorkFactory _unitOfWork;
    private readonly TimeProvider _time;
    private readonly ILogger<VideoStreamMonitor> _logger;
    private readonly VideoSettings _settings;
    private readonly Lock _gate = new();
    private readonly Queue<long> _recentFrames = new();

    private Channel<VideoFrame> _frames;
    private CancellationTokenSource? _stop;
    private Task? _loop;
    private string? _provider;
    private VideoStreamState _state = VideoStreamState.Disconnected;
    private long _received;
    private long _dropped;
    private long _decodeErrors;
    private long _stalls;
    private long _reconnects;
    private long? _lastFrameTimestamp;
    private string? _lastError;

    public VideoStreamMonitor(
        IEnumerable<IVideoProvider> providers,
        AuthorizationService authorization,
        IUnitOfWorkFactory unitOfWork,
        IOptions<AppSettings> settings,
        TimeProvider time,
        ILogger<VideoStreamMonitor> logger)
    {
        ArgumentNullException.ThrowIfNull(settings);
        _providers = providers.ToDictionary(p => p.Name, StringComparer.Ordinal);
        _authorization = authorization;
        _unitOfWork = unitOfWork;
        _time = time;
        _logger = logger;
        _settings = settings.Value.Video ?? new VideoSettings();
        _frames = NewQueue();
    }

    /// <summary>Retry policy after the stream is lost. Tests shorten it.</summary>
    public ReconnectPolicy ReconnectPolicy { get; init; } = ReconnectPolicy.Default;

    public ChannelReader<VideoFrame> Frames
    {
        get
        {
            lock (_gate)
            {
                return _frames.Reader;
            }
        }
    }

    public VideoHealth Health
    {
        get
        {
            lock (_gate)
            {
                var now = _time.GetTimestamp();
                while (_recentFrames.Count > 0 && _time.GetElapsedTime(_recentFrames.Peek(), now) > TimeSpan.FromSeconds(1))
                {
                    _recentFrames.Dequeue();
                }

                return new VideoHealth(
                    _state,
                    _provider,
                    _received,
                    _dropped,
                    _decodeErrors,
                    _stalls,
                    _reconnects,
                    _recentFrames.Count,
                    _lastFrameTimestamp is { } last ? _time.GetElapsedTime(last, now) : null,
                    _lastError);
            }
        }
    }

    /// <summary>Opens a stream from an allowed provider and keeps it running in the background.</summary>
    public async Task ConnectAsync(VideoSourceProfile profile, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(profile);
        var actor = await _authorization.RequireAsync(Permission.ConnectVideoSources, cancellationToken).ConfigureAwait(false);
        if (!(_settings.AllowedProviders ?? []).Contains(profile.Provider, StringComparer.Ordinal) || !_providers.TryGetValue(profile.Provider, out var provider))
        {
            throw new AuthorizationDeniedException(DenialReason.RuleViolation, Permission.ConnectVideoSources, "That video provider is not available or not allowed by settings.");
        }

        await DisconnectAsync(cancellationToken).ConfigureAwait(false);
        await using (var uow = await _unitOfWork.BeginAsync(cancellationToken).ConfigureAwait(false))
        {
            await uow.AuditEvents.AppendAsync(
                AuditEvent.Create(Guid.NewGuid(), actor.UserId, FlightEventTypes.VideoOpened, "video_source", profile.Provider, _time.GetUtcNow()),
                cancellationToken).ConfigureAwait(false);
            await uow.CommitAsync(cancellationToken).ConfigureAwait(false);
        }

        lock (_gate)
        {
            _frames = NewQueue();
            _provider = provider.Name;
            _state = VideoStreamState.Connecting;
            _received = _dropped = _decodeErrors = _stalls = _reconnects = 0;
            _lastFrameTimestamp = null;
            _lastError = null;
            _recentFrames.Clear();
            _stop = new CancellationTokenSource();
            var stop = _stop.Token;
            _loop = Task.Run(() => RunAsync(provider, profile, stop), CancellationToken.None);
        }
    }

    public async Task DisconnectAsync(CancellationToken cancellationToken)
    {
        Task? loop;
        CancellationTokenSource? stop;
        lock (_gate)
        {
            loop = _loop;
            stop = _stop;
            _loop = null;
            _stop = null;
        }

        if (stop is not null)
        {
            await stop.CancelAsync().ConfigureAwait(false);
            if (loop is not null)
            {
                await loop.WaitAsync(cancellationToken).ConfigureAwait(ConfigureAwaitOptions.SuppressThrowing);
            }

            stop.Dispose();
        }

        lock (_gate)
        {
            _state = VideoStreamState.Disconnected;
            _frames.Writer.TryComplete();
        }
    }

    /// <summary>VID-003: recording only when switched on in settings and supported by the provider.</summary>
    public async Task<VideoRecordingDecision> RequestRecordingAsync(CancellationToken cancellationToken)
    {
        await _authorization.RequireAsync(Permission.RecordFlightSessions, cancellationToken).ConfigureAwait(false);
        if (!_settings.RecordingEnabled)
        {
            return new VideoRecordingDecision(false, "Video recording is switched off in settings.");
        }

        string? name;
        lock (_gate)
        {
            name = _provider;
        }

        if (name is null || !_providers.TryGetValue(name, out var provider))
        {
            return new VideoRecordingDecision(false, "No video stream is open.");
        }

        return provider.Capabilities.SupportsRecording
            ? new VideoRecordingDecision(false, "Recording support is not built yet; it needs an approved encoder (see ADR-0011).")
            : new VideoRecordingDecision(false, $"The {name} provider does not support recording.");
    }

    public async ValueTask DisposeAsync() => await DisconnectAsync(CancellationToken.None).ConfigureAwait(false);

    private Channel<VideoFrame> NewQueue() =>
        Channel.CreateBounded<VideoFrame>(
            new BoundedChannelOptions(_settings.FrameQueueCapacity) { FullMode = BoundedChannelFullMode.DropOldest, SingleWriter = true },
            _ => Interlocked.Increment(ref _dropped));

    private async Task RunAsync(IVideoProvider provider, VideoSourceProfile profile, CancellationToken stop)
    {
        var attempt = 0;
        var stallAfter = TimeSpan.FromMilliseconds(_settings.StallAfterMilliseconds);
        try
        {
            while (!stop.IsCancellationRequested)
            {
                var hadFrames = false;
                try
                {
                    await using var stream = await provider.OpenAsync(profile, stop).ConfigureAwait(false);
                    SetState(VideoStreamState.Streaming);
                    var stalls = 0;
                    while (true)
                    {
                        VideoFrame frame;
                        using (var timeout = new CancellationTokenSource(stallAfter, _time))
                        using (var linked = CancellationTokenSource.CreateLinkedTokenSource(stop, timeout.Token))
                        {
                            try
                            {
                                frame = await stream.ReadFrameAsync(linked.Token).ConfigureAwait(false);
                            }
                            catch (OperationCanceledException) when (!stop.IsCancellationRequested)
                            {
                                stalls++;
                                lock (_gate)
                                {
                                    _stalls++;
                                    _state = VideoStreamState.Stalled;
                                }

                                if (stalls >= StallsBeforeLost)
                                {
                                    throw new IOException("No video frames received for too long.");
                                }

                                continue;
                            }
                            catch (VideoDecodeException)
                            {
                                Interlocked.Increment(ref _decodeErrors);
                                continue;
                            }
                        }

                        stalls = 0;
                        hadFrames = true;
                        var now = _time.GetTimestamp();
                        lock (_gate)
                        {
                            _received++;
                            _lastFrameTimestamp = now;
                            _recentFrames.Enqueue(now);
                            if (_recentFrames.Count > 1_000)
                            {
                                _recentFrames.Dequeue();
                            }

                            _state = VideoStreamState.Streaming;
                            _frames.Writer.TryWrite(frame);
                        }
                    }
                }
                catch (Exception ex) when (ex is IOException or InvalidOperationException && !stop.IsCancellationRequested)
                {
                    lock (_gate)
                    {
                        _lastError = ex.Message;
                    }

                    LogStreamLost(_logger, provider.Name, ex.Message);
                }

                attempt = hadFrames ? 1 : attempt + 1;
                if (attempt > ReconnectPolicy.MaxAttempts)
                {
                    SetState(VideoStreamState.Faulted);
                    return;
                }

                SetState(VideoStreamState.Connecting);
                Interlocked.Increment(ref _reconnects);
                await Task.Delay(ReconnectPolicy.DelayFor(attempt, Random.Shared.NextDouble()), _time, stop).ConfigureAwait(false);
            }
        }
        catch (OperationCanceledException) when (stop.IsCancellationRequested)
        {
            // Disconnect requested.
        }
    }

    private void SetState(VideoStreamState state)
    {
        lock (_gate)
        {
            _state = state;
        }
    }

    [LoggerMessage(EventId = 5001, Level = LogLevel.Warning, Message = "Video stream from {Provider} lost: {Reason}")]
    private static partial void LogStreamLost(ILogger logger, string provider, string reason);
}

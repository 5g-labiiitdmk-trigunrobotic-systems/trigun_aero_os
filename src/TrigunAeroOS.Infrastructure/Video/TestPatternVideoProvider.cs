using TrigunAeroOS.Application.Abstractions.Video;

namespace TrigunAeroOS.Infrastructure.Video;

/// <summary>Knobs for tests. Production uses the defaults.</summary>
internal sealed record TestPatternOptions
{
    public TimeSpan FrameInterval { get; init; } = TimeSpan.FromMilliseconds(40);

    /// <summary>Every Nth frame fails to decode (0 = never).</summary>
    public int CorruptEvery { get; init; }

    /// <summary>After this many frames the stream goes silent (simulated stall).</summary>
    public int? SilentAfterFrames { get; init; }

    /// <summary>After this many frames the stream is lost.</summary>
    public int? DisconnectAfterFrames { get; init; }

    /// <summary>The first N opens fail, as if the camera were not there yet.</summary>
    public int FailOpens { get; init; }
}

/// <summary>
/// A synthetic 64×48 grey-ramp test pattern at 25 frames per second, so the video pipeline can be
/// exercised without a camera or codec (VID-001). It cannot record.
/// </summary>
internal sealed class TestPatternVideoProvider(TimeProvider time) : IVideoProvider
{
    public const string ProviderName = "TestPattern";
    private int _opens;

    public string Name => ProviderName;

    public VideoCapabilities Capabilities { get; } = new(SupportsRecording: false, Codecs: []);

    internal TestPatternOptions Options { get; set; } = new();

    public Task<IVideoFeed> OpenAsync(VideoSourceProfile profile, CancellationToken cancellationToken)
    {
        if (Interlocked.Increment(ref _opens) <= Options.FailOpens)
        {
            throw new IOException("The test pattern source is not available yet.");
        }

        return Task.FromResult<IVideoFeed>(new Feed(Options, time));
    }

    private sealed class Feed(TestPatternOptions options, TimeProvider time) : IVideoFeed
    {
        private const int Width = 64;
        private const int Height = 48;
        private long _sequence;

        public async ValueTask<VideoFrame> ReadFrameAsync(CancellationToken cancellationToken)
        {
            if (options.SilentAfterFrames is { } silent && _sequence >= silent)
            {
                await Task.Delay(Timeout.InfiniteTimeSpan, time, cancellationToken).ConfigureAwait(false);
            }

            if (options.DisconnectAfterFrames is { } disconnect && _sequence >= disconnect)
            {
                throw new IOException("The test pattern source went away.");
            }

            if (options.FrameInterval > TimeSpan.Zero)
            {
                await Task.Delay(options.FrameInterval, time, cancellationToken).ConfigureAwait(false);
            }

            var n = ++_sequence;
            if (options.CorruptEvery > 0 && n % options.CorruptEvery == 0)
            {
                throw new VideoDecodeException("Corrupt test frame.");
            }

            var pixels = new byte[Width * Height];
            for (var i = 0; i < pixels.Length; i++)
            {
                pixels[i] = (byte)((i % Width * 4) + n);
            }

            return new VideoFrame(n, time.GetUtcNow(), Width, Height, "Gray8", pixels);
        }

        public ValueTask DisposeAsync() => ValueTask.CompletedTask;
    }
}

namespace TrigunAeroOS.Application.Abstractions.Video;

/// <summary>What to open. Real cameras will add their own settings once hardware is known.</summary>
public sealed record VideoSourceProfile(string Provider);

/// <summary>One decoded frame. <see cref="Data"/> is raw pixels in <see cref="PixelFormat"/>.</summary>
public sealed record VideoFrame(long Sequence, DateTimeOffset CapturedAtUtc, int Width, int Height, string PixelFormat, ReadOnlyMemory<byte> Data);

/// <summary>What a provider can do. Recording is only offered when it says so (VID-003).</summary>
public sealed record VideoCapabilities(bool SupportsRecording, IReadOnlyList<string> Codecs);

/// <summary>
/// A video source family (VID-001, blueprint 7.8). Codecs, camera protocols and gimbal control are
/// unknown until hardware and vendor documents arrive (blueprint 3.9), so this build ships only a
/// synthetic test pattern. A real provider (for example one wrapping an approved FFmpeg build)
/// implements the same interface. Video is receive-only: there is no camera or gimbal control.
/// </summary>
public interface IVideoProvider
{
    string Name { get; }

    VideoCapabilities Capabilities { get; }

    Task<IVideoFeed> OpenAsync(VideoSourceProfile profile, CancellationToken cancellationToken);
}

/// <summary>An open stream. Throws <see cref="VideoDecodeException"/> for one bad frame (the stream goes on) and <see cref="IOException"/> when the stream is lost.</summary>
public interface IVideoFeed : IAsyncDisposable
{
    ValueTask<VideoFrame> ReadFrameAsync(CancellationToken cancellationToken);
}

/// <summary>A frame could not be decoded. Counted and skipped (VID-005).</summary>
public sealed class VideoDecodeException : Exception
{
    public VideoDecodeException()
    {
    }

    public VideoDecodeException(string message)
        : base(message)
    {
    }

    public VideoDecodeException(string message, Exception innerException)
        : base(message, innerException)
    {
    }
}

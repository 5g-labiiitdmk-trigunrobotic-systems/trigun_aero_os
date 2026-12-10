using TrigunAeroOS.Application.Abstractions.Telemetry;

namespace TrigunAeroOS.Infrastructure.Telemetry.Transports;

/// <summary>
/// Plays back a recorded trigun-sim/1 byte stream from the managed Flights folder (VEH-006).
/// Read-only by construction: it opens the file for reading and has no way to send anything,
/// so a replay can never issue a command (blueprint 11.2). Timed playback arrives in Phase 5.
/// </summary>
internal sealed class ReplayFileTransport(string fullPath, string displayName, int chunkBytes, TimeSpan chunkDelay, TimeProvider time) : ITelemetryTransport
{
    private FileStream? _stream;

    public string Description => $"replay {displayName}";

    public Task OpenAsync(CancellationToken cancellationToken)
    {
        try
        {
            _stream = new FileStream(fullPath, FileMode.Open, FileAccess.Read, FileShare.Read, bufferSize: 4096, useAsync: true);
            return Task.CompletedTask;
        }
        catch (UnauthorizedAccessException ex)
        {
            throw new IOException("The replay file cannot be read.", ex);
        }
    }

    public async ValueTask<int> ReadAsync(Memory<byte> buffer, CancellationToken cancellationToken)
    {
        if (_stream is null)
        {
            throw new InvalidOperationException("Open the transport first.");
        }

        if (chunkDelay > TimeSpan.Zero)
        {
            await Task.Delay(chunkDelay, time, cancellationToken).ConfigureAwait(false);
        }

        return await _stream.ReadAsync(buffer[..Math.Min(buffer.Length, chunkBytes)], cancellationToken).ConfigureAwait(false);
    }

    public async ValueTask DisposeAsync()
    {
        if (_stream is not null)
        {
            await _stream.DisposeAsync().ConfigureAwait(false);
            _stream = null;
        }
    }
}

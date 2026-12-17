using System.Net;
using System.Net.Sockets;
using TrigunAeroOS.Application.Abstractions.Telemetry;

namespace TrigunAeroOS.Infrastructure.Telemetry.Transports;

/// <summary>
/// Receives UDP datagrams on a local port, the usual way MAVLink reaches a ground station over a
/// network (Wi-Fi telemetry bridges, companion computers, SITL), ADR-0017. Receive only: the
/// socket is bound and read, and nothing is ever sent from it.
/// </summary>
internal sealed class UdpListenTransport(IPAddress bindAddress, int port) : ITelemetryTransport
{
    private UdpClient? _client;
    private byte[] _leftover = [];
    private int _leftoverOffset;

    public string Description => $"UDP port {port}";

    public Task OpenAsync(CancellationToken cancellationToken)
    {
        try
        {
            _client = new UdpClient(new IPEndPoint(bindAddress, port));
        }
        catch (SocketException ex)
        {
            throw new IOException(ex.SocketErrorCode == SocketError.AddressAlreadyInUse
                ? $"UDP port {port} is already used by another program (perhaps another ground station)."
                : $"UDP port {port} could not be opened: {ex.Message}", ex);
        }

        return Task.CompletedTask;
    }

    public async ValueTask<int> ReadAsync(Memory<byte> buffer, CancellationToken cancellationToken)
    {
        var client = _client ?? throw new InvalidOperationException("Open the transport first.");
        while (_leftoverOffset >= _leftover.Length)
        {
            // An empty datagram carries nothing; returning 0 would look like the end of the stream.
            try
            {
                var datagram = await client.ReceiveAsync(cancellationToken).ConfigureAwait(false);
                _leftover = datagram.Buffer;
                _leftoverOffset = 0;
            }
            catch (SocketException ex)
            {
                throw new IOException($"UDP port {port} stopped receiving: {ex.Message}", ex);
            }
        }

        var count = Math.Min(buffer.Length, _leftover.Length - _leftoverOffset);
        _leftover.AsSpan(_leftoverOffset, count).CopyTo(buffer.Span);
        _leftoverOffset += count;
        return count;
    }

    public ValueTask DisposeAsync()
    {
        _client?.Dispose();
        _client = null;
        return ValueTask.CompletedTask;
    }
}

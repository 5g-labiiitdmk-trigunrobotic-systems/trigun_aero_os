using System.Buffers;
using System.IO.Ports;
using System.Runtime.InteropServices;
using TrigunAeroOS.Application.Abstractions.Telemetry;

namespace TrigunAeroOS.Infrastructure.Telemetry.Transports;

/// <summary>
/// Receives bytes from a serial port: a USB telemetry radio or a flight controller's USB port
/// (ADR-0017). Receive only: the port is opened, read and closed, and nothing is ever written to it.
/// </summary>
internal sealed class SerialPortTransport(string portName, int baudRate) : ITelemetryTransport
{
    /// <summary>How long one blocking read waits before checking for cancellation again.</summary>
    private const int ReadSliceMilliseconds = 250;

    private SerialPort? _port;

    public string Description => $"{portName} at {baudRate} baud";

    public Task OpenAsync(CancellationToken cancellationToken)
    {
        var port = new SerialPort(portName, baudRate, Parity.None, 8, StopBits.One)
        {
            Handshake = Handshake.None,
            ReadTimeout = ReadSliceMilliseconds,
            ReadBufferSize = 64 * 1024,
        };
        try
        {
            port.Open();
        }
        catch (Exception ex) when (ex is UnauthorizedAccessException or InvalidOperationException or ArgumentException)
        {
            port.Dispose();
            throw new IOException(ex is UnauthorizedAccessException
                ? $"{portName} is in use by another program, or access was refused."
                : $"{portName} could not be opened: {ex.Message}", ex);
        }
        catch (IOException)
        {
            port.Dispose();
            throw;
        }

        _port = port;
        return Task.CompletedTask;
    }

    public ValueTask<int> ReadAsync(Memory<byte> buffer, CancellationToken cancellationToken)
    {
        var port = _port ?? throw new InvalidOperationException("Open the transport first.");

        // SerialPort's async reads do not reliably honour cancellation on Windows, so read in short
        // blocking slices on a pool thread and check for cancellation between them.
        return new ValueTask<int>(Task.Run(
            () =>
            {
                var rented = ArrayPool<byte>.Shared.Rent(buffer.Length);
                try
                {
                    while (true)
                    {
                        cancellationToken.ThrowIfCancellationRequested();
                        try
                        {
                            var read = port.Read(rented, 0, buffer.Length);
                            rented.AsSpan(0, read).CopyTo(buffer.Span);
                            return read;
                        }
                        catch (TimeoutException)
                        {
                            // Nothing yet; check cancellation and wait again.
                        }
                        catch (InvalidOperationException ex)
                        {
                            throw new IOException($"{portName} was closed or unplugged.", ex);
                        }
                    }
                }
                finally
                {
                    ArrayPool<byte>.Shared.Return(rented);
                }
            },
            cancellationToken));
    }

    public ValueTask DisposeAsync()
    {
        try
        {
            _port?.Dispose();
        }
        catch (IOException)
        {
            // An unplugged port can fail to close; there is nothing left to release.
        }

        _port = null;
        return ValueTask.CompletedTask;
    }

    /// <summary>Serial ports on this PC, for the connection screen.</summary>
    public static IReadOnlyList<string> AvailablePorts()
    {
        try
        {
            return [.. SerialPort.GetPortNames().Distinct(StringComparer.OrdinalIgnoreCase).Order(StringComparer.OrdinalIgnoreCase)];
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or PlatformNotSupportedException or ExternalException)
        {
            return [];
        }
    }
}

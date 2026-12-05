using TrigunAeroOS.Application.Abstractions.Telemetry;
using TrigunAeroOS.Infrastructure.Telemetry.TrigunSim;
using static TrigunAeroOS.Infrastructure.Telemetry.TrigunSim.TrigunSimProtocol;

namespace TrigunAeroOS.Infrastructure.Telemetry.Transports;

/// <summary>Knobs for the simulator. Production uses the defaults; tests shorten or break things on purpose.</summary>
internal sealed record SimulatorOptions
{
    /// <summary>Time between telemetry bursts. Zero means as fast as the reader asks.</summary>
    public TimeSpan TickInterval { get; init; } = TimeSpan.FromMilliseconds(100);

    /// <summary>Synthetic home point. Not a real site; chosen so the circle crosses no special latitude.</summary>
    public double HomeLatitude { get; init; } = 10.0;

    public double HomeLongitude { get; init; } = 20.0;

    /// <summary>End of stream after this many bursts; 0 runs until closed.</summary>
    public int MaxTicks { get; init; }

    /// <summary>Simulates a lost link (IOException) after this many bursts; 0 never.</summary>
    public int DisconnectAfterTicks { get; init; }

    /// <summary>Stops sending (but keeps the link open) after this many bursts; 0 never.</summary>
    public int SilentAfterTicks { get; init; }

    /// <summary>The first N opens fail, like a port that is not available yet.</summary>
    public int FailOpens { get; init; }

    /// <summary>Mix in bad frames (FaultInjection scenario).</summary>
    public bool InjectFaults { get; init; }
}

/// <summary>
/// Generates trigun-sim/1 telemetry for a synthetic vehicle flying a circle (VEH-006). It is a
/// read-only byte source like any transport, so the real pipeline runs unchanged in tests and
/// development without hardware.
/// </summary>
internal sealed class SimulatorTransport(SimulatorOptions options, TimeProvider time, SimulatorOpenCounter openCounter) : ITelemetryTransport
{
    private const byte SystemId = 1;
    private readonly Queue<byte> _pending = new();
    private ushort _sequence;
    private int _tick;
    private bool _open;

    public string Description => options.InjectFaults ? "simulator (fault injection)" : "simulator";

    public Task OpenAsync(CancellationToken cancellationToken)
    {
        if (openCounter.Next() <= options.FailOpens)
        {
            throw new IOException("Simulated source is not available.");
        }

        _open = true;
        return Task.CompletedTask;
    }

    public async ValueTask<int> ReadAsync(Memory<byte> buffer, CancellationToken cancellationToken)
    {
        if (!_open)
        {
            throw new InvalidOperationException("Open the transport first.");
        }

        if (_pending.Count == 0)
        {
            if (options.MaxTicks > 0 && _tick >= options.MaxTicks)
            {
                return 0;
            }

            if (options.DisconnectAfterTicks > 0 && _tick >= options.DisconnectAfterTicks)
            {
                throw new IOException("Simulated link lost.");
            }

            if (options.SilentAfterTicks > 0 && _tick >= options.SilentAfterTicks)
            {
                await Task.Delay(Timeout.InfiniteTimeSpan, time, cancellationToken).ConfigureAwait(false);
            }

            if (options.TickInterval > TimeSpan.Zero)
            {
                await Task.Delay(options.TickInterval, time, cancellationToken).ConfigureAwait(false);
            }

            foreach (var b in NextBurst())
            {
                _pending.Enqueue(b);
            }
        }

        var count = Math.Min(buffer.Length, _pending.Count);
        var span = buffer.Span;
        for (var i = 0; i < count; i++)
        {
            span[i] = _pending.Dequeue();
        }

        return count;
    }

    public ValueTask DisposeAsync()
    {
        _open = false;
        return ValueTask.CompletedTask;
    }

    private IEnumerable<byte> NextBurst()
    {
        var t = _tick++;
        var now = time.GetUtcNow().ToUnixTimeMilliseconds();

        // A 200 m radius circle, one lap per 60 bursts.
        var angle = 2 * Math.PI * (t % 60) / 60.0;
        const double radiusDeg = 200.0 / 111_320.0;
        var lat = options.HomeLatitude + (radiusDeg * Math.Cos(angle));
        var lon = options.HomeLongitude + (radiusDeg * Math.Sin(angle) / Math.Cos(options.HomeLatitude * Math.PI / 180));
        var heading = (ushort)((((angle * 180 / Math.PI) + 90) % 360) * 100);
        var battery = (byte)Math.Max(0, 100 - (t / 10));

        var frames = new List<byte[]>
        {
            Next(Heartbeat, Prefix(SystemId, now, CommonPrefixLength)),
            Next(Position, PositionPayload(SystemId, now, (int)Math.Round(lat * 1e7), (int)Math.Round(lon * 1e7), 120_000, 40_000)),
            Next(Motion, MotionPayload(SystemId, now, 1_200, heading, 250, -150)),
            Next(TrigunSimProtocol.Battery, BatteryPayload(SystemId, now, 15_800, battery)),
        };

        if (options.InjectFaults)
        {
            frames.AddRange(Faults(t, now));
        }

        return frames.SelectMany(f => f);
    }

    /// <summary>One kind of fault per burst, in rotation, so every kind appears within ten bursts.</summary>
    private IEnumerable<byte[]> Faults(int tick, long now)
    {
        switch (tick % 10)
        {
            case 1:
                yield return [0x00, 0x13, 0x37, 0xFF]; // line noise between frames
                break;
            case 2:
                var oversized = Frame(Heartbeat, _sequence++, Prefix(SystemId, now, CommonPrefixLength));
                oversized[6] = MaxPayloadLength + 1;
                yield return oversized;
                break;
            case 3:
                var corrupt = Next(Heartbeat, Prefix(SystemId, now, CommonPrefixLength));
                corrupt[^1] ^= 0xFF;
                yield return corrupt;
                break;
            case 4:
                yield return Next(0x7F, Prefix(SystemId, now, CommonPrefixLength)); // unknown message type
                break;
            case 5:
                yield return Next(Motion, MotionPayload(SystemId, now, 1_200, 65_000, 250, -150)); // heading 650 degrees
                break;
            case 6:
                yield return Next(Motion, MotionPayload(SystemId, now, NotAvailableUInt16, NotAvailableUInt16, NotAvailableInt16, NotAvailableInt16)); // all fields missing
                break;
            case 7:
                yield return Next(TrigunSim.TrigunSimProtocol.Battery, BatteryPayload(SystemId, now - 60_000, 15_800, 90)); // a minute old
                break;
            case 8:
                _sequence += 3; // three frames lost in transit
                yield return Next(Heartbeat, Prefix(SystemId, now, CommonPrefixLength));
                break;
            case 9:
                yield return Next(Position, [SystemId, 0x01, 0x02]); // payload too short for its type
                break;
            default:
                break;
        }
    }

    private byte[] Next(byte type, byte[] payload) => Frame(type, _sequence++, payload);
}

/// <summary>Counts opens across reconnects, so "fail the first N opens" works for one connection.</summary>
internal sealed class SimulatorOpenCounter
{
    private int _opens;

    public int Next() => Interlocked.Increment(ref _opens);
}

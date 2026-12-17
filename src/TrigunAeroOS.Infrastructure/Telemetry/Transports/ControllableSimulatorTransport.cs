using TrigunAeroOS.Application.Abstractions.Telemetry;
using TrigunAeroOS.Infrastructure.Simulation;
using static TrigunAeroOS.Infrastructure.Telemetry.TrigunSim.TrigunSimProtocol;

namespace TrigunAeroOS.Infrastructure.Telemetry.Transports;

/// <summary>
/// Telemetry from the controllable simulated vehicle (ADR-0017), encoded as trigun-sim/1 so it
/// runs through the same receive-only pipeline as every other source. Like every transport it
/// only produces bytes; the flight controls reach the simulated vehicle through
/// <see cref="Application.Abstractions.Simulation.ISimulatedVehicle"/>, never through here.
/// </summary>
internal sealed class ControllableSimulatorTransport(SimulatedVehicle vehicle, TimeProvider time, TimeSpan tickInterval) : ITelemetryTransport
{
    private const byte SystemId = 1;
    private readonly Queue<byte> _pending = new();
    private ushort _sequence;
    private DateTimeOffset _last;
    private bool _open;

    public string Description => "simulator (controllable)";

    public Task OpenAsync(CancellationToken cancellationToken)
    {
        vehicle.Reset();
        _last = time.GetUtcNow();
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
            if (tickInterval > TimeSpan.Zero)
            {
                await Task.Delay(tickInterval, time, cancellationToken).ConfigureAwait(false);
            }

            var now = time.GetUtcNow();
            var state = vehicle.Advance(now - _last);
            _last = now;
            foreach (var b in Burst(state, now.ToUnixTimeMilliseconds()))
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

    private IEnumerable<byte> Burst(SimulatedVehicleState s, long now)
    {
        var frames = new[]
        {
            Frame(Heartbeat, _sequence++, Prefix(SystemId, now, CommonPrefixLength)),
            Frame(Position, _sequence++, PositionPayload(SystemId, now, (int)Math.Round(s.Latitude * 1e7), (int)Math.Round(s.Longitude * 1e7), (int)Math.Round(s.AltitudeMslMeters * 1000), (int)Math.Round(s.AltitudeRelativeMeters * 1000))),
            Frame(Motion, _sequence++, MotionPayload(SystemId, now, (ushort)Math.Round(s.GroundSpeedMetersPerSecond * 100), (ushort)(Math.Round(s.HeadingDegrees * 100) % 36000), (short)Math.Round(s.RollDegrees * 100), (short)Math.Round(s.PitchDegrees * 100))),
            Frame(TrigunSim.TrigunSimProtocol.Battery, _sequence++, BatteryPayload(SystemId, now, (ushort)Math.Round(s.BatteryVolts * 1000), (byte)Math.Round(s.BatteryPercent))),
        };
        return frames.SelectMany(f => f);
    }
}

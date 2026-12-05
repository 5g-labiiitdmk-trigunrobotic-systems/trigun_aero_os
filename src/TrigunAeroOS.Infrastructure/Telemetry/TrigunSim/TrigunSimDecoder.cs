using System.Buffers.Binary;
using System.Globalization;
using TrigunAeroOS.Application.Abstractions.Telemetry;
using TrigunAeroOS.Domain.Telemetry;
using static TrigunAeroOS.Infrastructure.Telemetry.TrigunSim.TrigunSimProtocol;

namespace TrigunAeroOS.Infrastructure.Telemetry.TrigunSim;

/// <summary>
/// Decoder for trigun-sim/1. Works on a bounded buffer, never allocates per byte, resynchronises
/// after any bad frame, and maps the four message types onto <see cref="TelemetrySample"/>.
/// </summary>
internal sealed class TrigunSimDecoder : ITelemetryDecoder
{
    public string ProtocolId => Id;

    public int MaxFrameLength => TrigunSimProtocol.MaxFrameLength;

    public int SequenceModulo => TrigunSimProtocol.SequenceModulo;

    public int Decode(ReadOnlySpan<byte> buffer, DateTimeOffset receivedAtUtc, ICollection<DecodeEvent> output)
    {
        ArgumentNullException.ThrowIfNull(output);
        var pos = 0;
        while (buffer.Length - pos >= 2)
        {
            if (buffer[pos] != Sync1 || buffer[pos + 1] != Sync2)
            {
                var next = buffer[(pos + 1)..].IndexOf(Sync1);
                pos = next < 0 ? buffer.Length : pos + 1 + next;
                output.Add(DecodeEvent.Of(DecodeProblem.SkippedBytes));
                continue;
            }

            if (buffer.Length - pos < HeaderLength)
            {
                break;
            }

            int payloadLength = buffer[pos + 6];
            if (payloadLength > MaxPayloadLength)
            {
                output.Add(DecodeEvent.Of(DecodeProblem.Oversized));
                pos += 2;
                continue;
            }

            var total = HeaderLength + payloadLength + ChecksumLength;
            if (buffer.Length - pos < total)
            {
                break;
            }

            var frame = buffer.Slice(pos, total);
            var expected = BinaryPrimitives.ReadUInt16LittleEndian(frame[(HeaderLength + payloadLength)..]);
            if (Crc16(frame[2..(HeaderLength + payloadLength)]) != expected)
            {
                // A corrupt length could hide a real frame inside, so only skip the sync bytes.
                output.Add(DecodeEvent.Of(DecodeProblem.BadChecksum));
                pos += 2;
                continue;
            }

            pos += total;
            if (frame[2] != TrigunSimProtocol.Version)
            {
                output.Add(DecodeEvent.Of(DecodeProblem.UnsupportedVersion));
                continue;
            }

            var sequence = BinaryPrimitives.ReadUInt16LittleEndian(frame[4..]);
            output.Add(ParsePayload(frame[3], sequence, frame.Slice(HeaderLength, payloadLength), receivedAtUtc));
        }

        return pos;
    }

    private static DecodeEvent ParsePayload(byte type, ushort sequence, ReadOnlySpan<byte> p, DateTimeOffset receivedAtUtc)
    {
        var expectedLength = type switch
        {
            Heartbeat => CommonPrefixLength,
            Position => PositionPayloadLength,
            Motion => MotionPayloadLength,
            Battery => BatteryPayloadLength,
            _ => -1,
        };

        if (expectedLength < 0)
        {
            return DecodeEvent.Of(DecodeProblem.UnsupportedMessage);
        }

        if (p.Length != expectedLength)
        {
            return DecodeEvent.Of(DecodeProblem.Malformed);
        }

        var unixMs = BinaryPrimitives.ReadInt64LittleEndian(p[1..]);
        if (unixMs < 0 || unixMs > DateTimeOffset.MaxValue.ToUnixTimeMilliseconds())
        {
            return DecodeEvent.Of(DecodeProblem.Malformed);
        }

        var sample = new TelemetrySample
        {
            ProtocolId = Id,
            SourceId = p[0].ToString(CultureInfo.InvariantCulture),
            Sequence = sequence,
            SourceTimestampUtc = DateTimeOffset.FromUnixTimeMilliseconds(unixMs),
            ReceivedAtUtc = receivedAtUtc,
        };

        return DecodeEvent.Of(type switch
        {
            Heartbeat => sample with { IsHeartbeat = true },
            Position => sample with
            {
                Latitude = Scaled(BinaryPrimitives.ReadInt32LittleEndian(p[9..]), 1e-7),
                Longitude = Scaled(BinaryPrimitives.ReadInt32LittleEndian(p[13..]), 1e-7),
                AltitudeMslMeters = Scaled(BinaryPrimitives.ReadInt32LittleEndian(p[17..]), 1e-3),
                AltitudeRelativeMeters = Scaled(BinaryPrimitives.ReadInt32LittleEndian(p[21..]), 1e-3),
            },
            Motion => sample with
            {
                GroundSpeedMetersPerSecond = Scaled(BinaryPrimitives.ReadUInt16LittleEndian(p[9..]), 0.01),
                HeadingDegrees = Scaled(BinaryPrimitives.ReadUInt16LittleEndian(p[11..]), 0.01),
                RollDegrees = Scaled(BinaryPrimitives.ReadInt16LittleEndian(p[13..]), 0.01),
                PitchDegrees = Scaled(BinaryPrimitives.ReadInt16LittleEndian(p[15..]), 0.01),
            },
            _ => sample with
            {
                BatteryVoltage = Scaled(BinaryPrimitives.ReadUInt16LittleEndian(p[9..]), 0.001),
                BatteryRemainingPercent = p[11] == NotAvailableByte ? null : p[11],
            },
        });
    }

    private static double? Scaled(int raw, double scale) => raw == NotAvailableInt32 ? null : raw * scale;

    private static double? Scaled(ushort raw, double scale) => raw == NotAvailableUInt16 ? null : raw * scale;

    private static double? Scaled(short raw, double scale) => raw == NotAvailableInt16 ? null : raw * scale;
}

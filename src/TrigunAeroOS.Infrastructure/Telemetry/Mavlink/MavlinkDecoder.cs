using System.Buffers.Binary;
using System.Globalization;
using TrigunAeroOS.Application.Abstractions.Telemetry;
using TrigunAeroOS.Domain.Telemetry;

namespace TrigunAeroOS.Infrastructure.Telemetry.Mavlink;

/// <summary>
/// Receive-only MAVLink decoder (ADR-0017). Reads MAVLink 2 frames, and MAVLink 1 frames for older
/// radios, and maps five common messages onto <see cref="TelemetrySample"/>:
/// HEARTBEAT, SYS_STATUS (battery), ATTITUDE, GLOBAL_POSITION_INT and VFR_HUD.
/// <para>
/// It follows one vehicle: the first system whose autopilot component (component 1) sends a
/// heartbeat as an autopilot. Messages from other systems, ground stations, gimbals and
/// companion computers are ignored. Messages it does not use are skipped silently, as every
/// MAVLink receiver does: a link carries many message types and only these five are needed.
/// </para>
/// <para>
/// Signed MAVLink 2 frames are accepted but their signatures are not checked: nothing received
/// here can cause an action, so the signature only matters for commands (safety spec).
/// </para>
/// </summary>
internal sealed class MavlinkDecoder : ITelemetryDecoder
{
    public const string Id = "mavlink/2";

    internal const byte StxV1 = 0xFE;
    internal const byte StxV2 = 0xFD;
    internal const int V1HeaderLength = 6;
    internal const int V2HeaderLength = 10;
    internal const int SignatureLength = 13;
    internal const byte IncompatSigned = 0x01;
    internal const byte AutopilotComponent = 1;

    internal const uint MsgHeartbeat = 0;
    internal const uint MsgSysStatus = 1;
    internal const uint MsgAttitude = 30;
    internal const uint MsgGlobalPositionInt = 33;
    internal const uint MsgVfrHud = 74;

    private const byte MavTypeGcs = 6;
    private const byte MavAutopilotInvalid = 8;

    /// <summary>Largest frame: MAVLink 2 header, 255-byte payload, checksum and signature.</summary>
    private const int MaxFrame = V2HeaderLength + 255 + 2 + SignatureLength;

    private byte? _systemId;

    public string ProtocolId => Id;

    public int MaxFrameLength => MaxFrame;

    /// <summary>
    /// MAVLink numbers every frame, but most frames carry messages this decoder skips, so the
    /// numbers of the samples it produces always have gaps. Sequence checks are therefore off.
    /// </summary>
    public int SequenceModulo => 0;

    /// <summary>The vehicle being followed, once its first heartbeat has arrived.</summary>
    public byte? SystemId => _systemId;

    /// <summary>The CRC_EXTRA seed and base payload length of each message used (MAVLink common.xml).</summary>
    internal static bool TryGetMessageInfo(uint messageId, out byte crcExtra, out int length)
    {
        (crcExtra, length) = messageId switch
        {
            MsgHeartbeat => ((byte)50, 9),
            MsgSysStatus => ((byte)124, 31),
            MsgAttitude => ((byte)39, 28),
            MsgGlobalPositionInt => ((byte)104, 28),
            MsgVfrHud => ((byte)20, 20),
            _ => ((byte)0, 0),
        };
        return length > 0;
    }

    public int Decode(ReadOnlySpan<byte> buffer, DateTimeOffset receivedAtUtc, ICollection<DecodeEvent> output)
    {
        ArgumentNullException.ThrowIfNull(output);
        var pos = 0;
        Span<byte> scratch = stackalloc byte[255];
        while (pos < buffer.Length)
        {
            var stx = buffer[pos];
            if (stx is not (StxV1 or StxV2))
            {
                var next = buffer[(pos + 1)..].IndexOfAny(StxV1, StxV2);
                pos = next < 0 ? buffer.Length : pos + 1 + next;
                output.Add(DecodeEvent.Of(DecodeProblem.SkippedBytes));
                continue;
            }

            var v2 = stx == StxV2;
            var headerLength = v2 ? V2HeaderLength : V1HeaderLength;
            if (buffer.Length - pos < headerLength)
            {
                break;
            }

            var header = buffer.Slice(pos, headerLength);
            int payloadLength = header[1];
            byte incompat = v2 ? header[2] : (byte)0;
            var signed = (incompat & IncompatSigned) != 0;
            var total = headerLength + payloadLength + 2 + (signed ? SignatureLength : 0);
            if (buffer.Length - pos < total)
            {
                break;
            }

            var frame = buffer.Slice(pos, total);
            byte systemId = v2 ? header[5] : header[3];
            byte componentId = v2 ? header[6] : header[4];
            var messageId = v2 ? (uint)(header[7] | (header[8] << 8) | (header[9] << 16)) : header[5];

            if (!TryGetMessageInfo(messageId, out var crcExtra, out var baseLength))
            {
                // A message this decoder does not use. Its checksum cannot be checked without its
                // definition. Frames arrive back to back, so if another frame starts right after
                // it (or the data ends there) it is skipped whole; otherwise the start byte was
                // probably data inside a damaged frame, and the search goes on from the next byte.
                var after = pos + total;
                if (after == buffer.Length || buffer[after] is StxV1 or StxV2)
                {
                    pos = after;
                }
                else
                {
                    output.Add(DecodeEvent.Of(DecodeProblem.SkippedBytes));
                    pos += 1;
                }

                continue;
            }

            var payload = frame.Slice(headerLength, payloadLength);
            var expected = BinaryPrimitives.ReadUInt16LittleEndian(frame[(headerLength + payloadLength)..]);
            if (Crc(frame[1..(headerLength + payloadLength)], crcExtra) != expected)
            {
                // The start byte may have been data; look for the next frame just after it.
                output.Add(DecodeEvent.Of(DecodeProblem.BadChecksum));
                pos += 1;
                continue;
            }

            pos += total;
            if ((incompat & ~IncompatSigned) != 0)
            {
                // A MAVLink 2 feature this decoder does not know changes how the frame must be read.
                output.Add(DecodeEvent.Of(DecodeProblem.UnsupportedVersion));
                continue;
            }

            // MAVLink 1 sends the full payload; MAVLink 2 trims trailing zero bytes, which are restored here.
            if ((!v2 && payloadLength != baseLength) || (v2 && payloadLength == 0))
            {
                output.Add(DecodeEvent.Of(DecodeProblem.Malformed));
                continue;
            }

            var full = scratch[..Math.Max(baseLength, payloadLength)];
            full.Clear();
            payload.CopyTo(full);

            if (messageId == MsgHeartbeat)
            {
                if (_systemId is null && componentId == AutopilotComponent && IsVehicleAutopilot(full))
                {
                    _systemId = systemId;
                }
            }

            if (_systemId != systemId || componentId != AutopilotComponent)
            {
                continue;
            }

            var sample = Map(messageId, full, systemId, receivedAtUtc);
            if (sample is not null)
            {
                output.Add(DecodeEvent.Of(sample));
            }
        }

        return pos;
    }

    /// <summary>The name used for the vehicle until the operator links it to a Fleet entry.</summary>
    internal static string SourceName(byte systemId) => "MAVLink system " + systemId.ToString(CultureInfo.InvariantCulture);

    /// <summary>MAVLink's checksum: CRC-16/MCRF4XX over the frame after the start byte, then the message's CRC_EXTRA.</summary>
    internal static ushort Crc(ReadOnlySpan<byte> data, byte crcExtra)
    {
        ushort crc = 0xFFFF;
        foreach (var b in data)
        {
            crc = Accumulate(crc, b);
        }

        return Accumulate(crc, crcExtra);
    }

    private static ushort Accumulate(ushort crc, byte b)
    {
        var tmp = (byte)(b ^ (byte)(crc & 0xFF));
        tmp ^= (byte)(tmp << 4);
        return (ushort)((crc >> 8) ^ (tmp << 8) ^ (tmp << 3) ^ (tmp >> 4));
    }

    private static bool IsVehicleAutopilot(ReadOnlySpan<byte> heartbeat)
    {
        var type = heartbeat[4];
        var autopilot = heartbeat[5];
        return type != MavTypeGcs && autopilot != MavAutopilotInvalid;
    }

    private static TelemetrySample? Map(uint messageId, ReadOnlySpan<byte> p, byte systemId, DateTimeOffset receivedAtUtc)
    {
        var sample = new TelemetrySample { ProtocolId = Id, SourceId = SourceName(systemId), ReceivedAtUtc = receivedAtUtc };
        switch (messageId)
        {
            case MsgHeartbeat:
                return sample with { IsHeartbeat = true };

            case MsgSysStatus:
                {
                    var millivolts = BinaryPrimitives.ReadUInt16LittleEndian(p[14..]);
                    var remaining = (sbyte)p[30];
                    if (millivolts == ushort.MaxValue && remaining < 0)
                    {
                        return null;
                    }

                    return sample with
                    {
                        BatteryVoltage = millivolts == ushort.MaxValue ? null : millivolts / 1000.0,
                        BatteryRemainingPercent = remaining < 0 ? null : remaining,
                    };
                }

            case MsgAttitude:
                return sample with
                {
                    RollDegrees = Degrees(BinaryPrimitives.ReadSingleLittleEndian(p[4..])),
                    PitchDegrees = Degrees(BinaryPrimitives.ReadSingleLittleEndian(p[8..])),
                };

            case MsgGlobalPositionInt:
                {
                    var lat = BinaryPrimitives.ReadInt32LittleEndian(p[4..]);
                    var lon = BinaryPrimitives.ReadInt32LittleEndian(p[8..]);
                    var vx = BinaryPrimitives.ReadInt16LittleEndian(p[20..]);
                    var vy = BinaryPrimitives.ReadInt16LittleEndian(p[22..]);
                    var heading = BinaryPrimitives.ReadUInt16LittleEndian(p[26..]);

                    // Latitude and longitude 0,0 is how many autopilots report "no position yet".
                    var hasPosition = lat != 0 || lon != 0;
                    return sample with
                    {
                        Latitude = hasPosition ? lat / 1e7 : null,
                        Longitude = hasPosition ? lon / 1e7 : null,
                        AltitudeMslMeters = hasPosition ? BinaryPrimitives.ReadInt32LittleEndian(p[12..]) / 1000.0 : null,
                        AltitudeRelativeMeters = hasPosition ? BinaryPrimitives.ReadInt32LittleEndian(p[16..]) / 1000.0 : null,
                        GroundSpeedMetersPerSecond = hasPosition ? Math.Sqrt(((double)vx * vx) + ((double)vy * vy)) / 100.0 : null,
                        HeadingDegrees = heading == ushort.MaxValue ? null : heading / 100.0,
                    };
                }

            case MsgVfrHud:
                return sample with { GroundSpeedMetersPerSecond = BinaryPrimitives.ReadSingleLittleEndian(p[4..]) };

            default:
                return null;
        }
    }

    private static double Degrees(float radians) => radians * (180.0 / Math.PI);
}

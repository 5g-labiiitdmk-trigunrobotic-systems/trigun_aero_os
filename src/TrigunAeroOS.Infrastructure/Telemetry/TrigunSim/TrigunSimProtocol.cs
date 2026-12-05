using System.Buffers.Binary;

namespace TrigunAeroOS.Infrastructure.Telemetry.TrigunSim;

/// <summary>
/// "trigun-sim/1": a small binary protocol defined by this project for the simulator and replay
/// files (docs/formats/trigun-sim-v1.md). It is NOT a vehicle protocol and is not compatible
/// with any autopilot. It exists so the whole pipeline (framing, checksums, limits, parsing,
/// normalisation) can be built and tested without hardware while the owner chooses real
/// protocols (ADR-0006 item 3).
/// </summary>
internal static class TrigunSimProtocol
{
    public const string Id = "trigun-sim/1";
    public const byte Sync1 = 0xA5;
    public const byte Sync2 = 0x5A;
    public const byte Version = 1;
    public const int HeaderLength = 7;
    public const int ChecksumLength = 2;
    public const int MaxPayloadLength = 64;
    public const int MaxFrameLength = HeaderLength + MaxPayloadLength + ChecksumLength;
    public const int SequenceModulo = 65536;

    /// <summary>Every payload starts with system id (1 byte) and sender time in Unix milliseconds (8 bytes).</summary>
    public const int CommonPrefixLength = 9;

    public const byte Heartbeat = 0x01;
    public const byte Position = 0x02;
    public const byte Motion = 0x03;
    public const byte Battery = 0x04;

    public const int PositionPayloadLength = CommonPrefixLength + 16;
    public const int MotionPayloadLength = CommonPrefixLength + 8;
    public const int BatteryPayloadLength = CommonPrefixLength + 3;

    /// <summary>"Not available" markers. A missing value is never sent as zero.</summary>
    public const int NotAvailableInt32 = int.MinValue;
    public const ushort NotAvailableUInt16 = ushort.MaxValue;
    public const short NotAvailableInt16 = short.MinValue;
    public const byte NotAvailableByte = byte.MaxValue;

    /// <summary>CRC-16/CCITT-FALSE (poly 0x1021, init 0xFFFF, no reflection, no final XOR).</summary>
    public static ushort Crc16(ReadOnlySpan<byte> data)
    {
        ushort crc = 0xFFFF;
        foreach (var b in data)
        {
            crc ^= (ushort)(b << 8);
            for (var i = 0; i < 8; i++)
            {
                crc = (crc & 0x8000) != 0 ? (ushort)((crc << 1) ^ 0x1021) : (ushort)(crc << 1);
            }
        }

        return crc;
    }

    /// <summary>Builds a frame. Used by the simulator and by tests; the payload length is not checked so tests can build bad frames.</summary>
    public static byte[] Frame(byte messageType, ushort sequence, ReadOnlySpan<byte> payload, byte version = Version)
    {
        var frame = new byte[HeaderLength + payload.Length + ChecksumLength];
        frame[0] = Sync1;
        frame[1] = Sync2;
        frame[2] = version;
        frame[3] = messageType;
        BinaryPrimitives.WriteUInt16LittleEndian(frame.AsSpan(4), sequence);
        frame[6] = checked((byte)payload.Length);
        payload.CopyTo(frame.AsSpan(HeaderLength));
        var crc = Crc16(frame.AsSpan(2, HeaderLength - 2 + payload.Length));
        BinaryPrimitives.WriteUInt16LittleEndian(frame.AsSpan(HeaderLength + payload.Length), crc);
        return frame;
    }

    public static byte[] Prefix(byte systemId, long unixMilliseconds, int totalLength)
    {
        var payload = new byte[totalLength];
        payload[0] = systemId;
        BinaryPrimitives.WriteInt64LittleEndian(payload.AsSpan(1), unixMilliseconds);
        return payload;
    }

    public static byte[] PositionPayload(byte systemId, long unixMs, int latE7, int lonE7, int altMslMm, int altRelMm)
    {
        var p = Prefix(systemId, unixMs, PositionPayloadLength);
        BinaryPrimitives.WriteInt32LittleEndian(p.AsSpan(9), latE7);
        BinaryPrimitives.WriteInt32LittleEndian(p.AsSpan(13), lonE7);
        BinaryPrimitives.WriteInt32LittleEndian(p.AsSpan(17), altMslMm);
        BinaryPrimitives.WriteInt32LittleEndian(p.AsSpan(21), altRelMm);
        return p;
    }

    public static byte[] MotionPayload(byte systemId, long unixMs, ushort groundSpeedCmS, ushort headingCdeg, short rollCdeg, short pitchCdeg)
    {
        var p = Prefix(systemId, unixMs, MotionPayloadLength);
        BinaryPrimitives.WriteUInt16LittleEndian(p.AsSpan(9), groundSpeedCmS);
        BinaryPrimitives.WriteUInt16LittleEndian(p.AsSpan(11), headingCdeg);
        BinaryPrimitives.WriteInt16LittleEndian(p.AsSpan(13), rollCdeg);
        BinaryPrimitives.WriteInt16LittleEndian(p.AsSpan(15), pitchCdeg);
        return p;
    }

    public static byte[] BatteryPayload(byte systemId, long unixMs, ushort millivolts, byte remainingPercent)
    {
        var p = Prefix(systemId, unixMs, BatteryPayloadLength);
        BinaryPrimitives.WriteUInt16LittleEndian(p.AsSpan(9), millivolts);
        p[11] = remainingPercent;
        return p;
    }
}

using TrigunAeroOS.Application.Abstractions.Telemetry;
using TrigunAeroOS.Domain.Telemetry;
using TrigunAeroOS.Infrastructure.Telemetry.Mavlink;

namespace TrigunAeroOS.Infrastructure.Tests.Telemetry;

/// <summary>
/// The MAVLink decoder against frames made by pymavlink 2.4 (an independent implementation of the
/// MAVLink common dialect), so the checksums and field layouts are checked against more than this
/// project's own encoder. The script that made them is in CLAUDE_LOG entry 13.
/// </summary>
public sealed class MavlinkDecoderTests
{
    // ArduPilot quadcopter, system 1, component 1, armed.
    private const string HeartbeatV2 = "FD09000000010100000004000000020381030306DA";

    // 15.8 V, 76 % remaining.
    private const string SysStatusV2 = "FD1F0000000101010000000000000000000000000000F401B83DFFFF0000000000000000000000004C6F40";

    // Roll 0.1 rad, pitch -0.2 rad; trailing zero bytes trimmed as MAVLink 2 does.
    private const string AttitudeV2 = "FD1000000001011E0000E8030000CDCCCC3DCDCC4CBE0000C03F61B4";

    // 12.3456789, -45.6789012, 150 m MSL, 50 m above home, vx 3 m/s, vy -4 m/s, heading 90 degrees.
    private const string GlobalPositionV2 = "FD1C0000000101210000E803000015CD5B07ECF3C5E4F049020050C300002C0170FE0A0028231C5B";

    // Ground speed 4.5 m/s.
    private const string VfrHudV2 = "FD1300000001014A00000000A04000009040000016430000003F5A002862B3";

    // GPS_RAW_INT: valid, but not a message this decoder uses.
    private const string GpsRawV2 = "FD1E0000000101180000E80300000000000015CD5B07ECF3C5E4F049020064006400F4012823030CB18E";

    // A ground station's heartbeat (system 255, component 190).
    private const string GcsHeartbeatV2 = "FD09000000FFBE0000000000000006080004033D48";

    // A second vehicle (system 2, PX4) and its position.
    private const string OtherHeartbeatV2 = "FD09000000020100000000000000020C000303CDE9";
    private const string OtherPositionV2 = "FD090000000201210000E8030000010000000190E3";

    // MAVLink 1 heartbeat and position (heading unknown, 65535).
    private const string HeartbeatV1 = "FE0900010100000000000203000303D598";
    private const string GlobalPositionV1 = "FE1C00010121E803000015CD5B07ECF3C5E4F049020050C300002C0170FE0A00FFFF8EC2";

    private static readonly DateTimeOffset Received = new(2026, 12, 17, 10, 0, 0, TimeSpan.Zero);

    [Fact]
    public void Decodes_an_ArduPilot_stream_into_samples()
    {
        var (samples, problems, consumed, total) = Decode(HeartbeatV2, SysStatusV2, AttitudeV2, GlobalPositionV2, VfrHudV2);

        Assert.Equal(total, consumed);
        Assert.Empty(problems);
        Assert.Equal(5, samples.Count);
        Assert.All(samples, s => Assert.Equal("MAVLink system 1", s.SourceId));
        Assert.All(samples, s => Assert.Equal(MavlinkDecoder.Id, s.ProtocolId));
        Assert.True(samples[0].IsHeartbeat);

        Assert.Equal(15.8, samples[1].BatteryVoltage!.Value, 3);
        Assert.Equal(76, samples[1].BatteryRemainingPercent);

        Assert.Equal(0.1 * 180 / Math.PI, samples[2].RollDegrees!.Value, 3);
        Assert.Equal(-0.2 * 180 / Math.PI, samples[2].PitchDegrees!.Value, 3);

        var p = samples[3];
        Assert.Equal(12.3456789, p.Latitude!.Value, 7);
        Assert.Equal(-45.6789012, p.Longitude!.Value, 7);
        Assert.Equal(150.0, p.AltitudeMslMeters!.Value, 3);
        Assert.Equal(50.0, p.AltitudeRelativeMeters!.Value, 3);
        Assert.Equal(5.0, p.GroundSpeedMetersPerSecond!.Value, 3);
        Assert.Equal(90.0, p.HeadingDegrees!.Value, 3);

        Assert.Equal(4.5, samples[4].GroundSpeedMetersPerSecond!.Value, 3);
        Assert.All(samples, s => Assert.Empty(TelemetrySampleValidator.Check(s, TimeSpan.FromSeconds(2), TimeSpan.FromSeconds(2)).InvalidFields));
    }

    [Fact]
    public void Same_result_when_bytes_arrive_one_at_a_time()
    {
        var bytes = Bytes(HeartbeatV2, SysStatusV2, AttitudeV2, GlobalPositionV2, VfrHudV2);
        var decoder = new MavlinkDecoder();
        var events = new List<DecodeEvent>();
        var pending = new List<byte>();
        foreach (var b in bytes)
        {
            pending.Add(b);
            var consumed = decoder.Decode(pending.ToArray(), Received, events);
            pending.RemoveRange(0, consumed);
        }

        Assert.Empty(pending);
        Assert.Equal(5, events.Count(e => e.Sample is not null));
        Assert.DoesNotContain(events, e => e.Problem is not null);
    }

    [Fact]
    public void Nothing_is_shown_before_the_first_autopilot_heartbeat()
    {
        var (samples, _, _, _) = Decode(GlobalPositionV2, HeartbeatV2, GlobalPositionV2);

        Assert.Equal(2, samples.Count);
        Assert.True(samples[0].IsHeartbeat);
        Assert.NotNull(samples[1].Latitude);
    }

    [Fact]
    public void Follows_one_vehicle_and_ignores_ground_stations_and_other_systems()
    {
        var decoder = new MavlinkDecoder();
        var (samples, problems, _, _) = Decode(decoder, GcsHeartbeatV2, HeartbeatV2, OtherHeartbeatV2, OtherPositionV2, GlobalPositionV2);

        Assert.Equal((byte)1, decoder.SystemId);
        Assert.Empty(problems);
        Assert.Equal(2, samples.Count);
        Assert.All(samples, s => Assert.Equal("MAVLink system 1", s.SourceId));
        Assert.Equal(12.3456789, samples[1].Latitude!.Value, 7);
    }

    [Fact]
    public void A_ground_station_heartbeat_alone_never_starts_following()
    {
        var decoder = new MavlinkDecoder();
        var (samples, _, _, _) = Decode(decoder, GcsHeartbeatV2, GcsHeartbeatV2);

        Assert.Null(decoder.SystemId);
        Assert.Empty(samples);
    }

    [Fact]
    public void Messages_it_does_not_use_are_skipped_quietly()
    {
        var (samples, problems, consumed, total) = Decode(HeartbeatV2, GpsRawV2, GlobalPositionV2);

        Assert.Equal(total, consumed);
        Assert.Empty(problems);
        Assert.Equal(2, samples.Count);
    }

    [Fact]
    public void A_corrupted_frame_is_counted_and_the_next_frame_still_decodes()
    {
        var corrupt = Bytes(GlobalPositionV2);
        corrupt[15] ^= 0x55;
        var bytes = Bytes(HeartbeatV2).Concat(corrupt).Concat(Bytes(VfrHudV2)).ToArray();

        var events = new List<DecodeEvent>();
        var consumed = new MavlinkDecoder().Decode(bytes, Received, events);

        Assert.Equal(bytes.Length, consumed);
        Assert.Contains(events, e => e.Problem == DecodeProblem.BadChecksum);
        var samples = events.Where(e => e.Sample is not null).Select(e => e.Sample!).ToList();
        Assert.Equal(2, samples.Count);
        Assert.Equal(4.5, samples[1].GroundSpeedMetersPerSecond!.Value, 3);
    }

    [Fact]
    public void Line_noise_between_frames_is_skipped()
    {
        var bytes = new byte[] { 0x00, 0x13, 0x37, 0x42 }.Concat(Bytes(HeartbeatV2)).Concat(new byte[] { 0x99 }).Concat(Bytes(VfrHudV2)).ToArray();

        var events = new List<DecodeEvent>();
        var consumed = new MavlinkDecoder().Decode(bytes, Received, events);

        Assert.Equal(bytes.Length, consumed);
        Assert.Contains(events, e => e.Problem == DecodeProblem.SkippedBytes);
        Assert.Equal(2, events.Count(e => e.Sample is not null));
    }

    [Fact]
    public void MAVLink_1_frames_decode_and_an_unknown_heading_stays_unknown()
    {
        var (samples, problems, _, _) = Decode(HeartbeatV1, GlobalPositionV1);

        Assert.Empty(problems);
        Assert.Equal(2, samples.Count);
        Assert.Equal(12.3456789, samples[1].Latitude!.Value, 7);
        Assert.Null(samples[1].HeadingDegrees);
    }

    [Fact]
    public void Signed_frames_are_read()
    {
        var signed = Resign(Bytes(GlobalPositionV2), incompatFlags: MavlinkDecoder.IncompatSigned, crcExtra: 104, appendSignature: true);

        var (samples, problems, consumed, total) = Decode(Bytes(HeartbeatV2).Concat(signed).ToArray());

        Assert.Equal(total, consumed);
        Assert.Empty(problems);
        Assert.Equal(2, samples.Count);
        Assert.NotNull(samples[1].Latitude);
    }

    [Fact]
    public void Frames_with_unknown_incompatible_features_are_refused()
    {
        var odd = Resign(Bytes(GlobalPositionV2), incompatFlags: 0x02, crcExtra: 104, appendSignature: false);

        var (samples, problems, _, _) = Decode(Bytes(HeartbeatV2).Concat(odd).ToArray());

        Assert.Single(samples);
        Assert.Contains(DecodeProblem.UnsupportedVersion, problems);
    }

    [Fact]
    public void Position_zero_zero_means_no_fix_yet()
    {
        var payload = new byte[28];
        BitConverter.GetBytes(1000u).CopyTo(payload, 0);
        BitConverter.GetBytes((ushort)9000).CopyTo(payload, 26);
        var frame = Frame(MavlinkDecoder.MsgGlobalPositionInt, payload, 104);

        var (samples, _, _, _) = Decode(Bytes(HeartbeatV2).Concat(frame).ToArray());

        Assert.Null(samples[1].Latitude);
        Assert.Null(samples[1].AltitudeRelativeMeters);
        Assert.Equal(90.0, samples[1].HeadingDegrees!.Value, 3);
    }

    [Fact]
    public void Garbage_never_stalls_the_reader()
    {
        var random = new Random(17);
        var decoder = new MavlinkDecoder();
        for (var round = 0; round < 200; round++)
        {
            var bytes = new byte[decoder.MaxFrameLength * 2];
            random.NextBytes(bytes);
            var consumed = decoder.Decode(bytes, Received, new List<DecodeEvent>());
            Assert.True(consumed > 0, "The decoder must make progress on a full buffer.");
        }
    }

    [Fact]
    public void Checksum_matches_the_published_MAVLink_algorithm()
    {
        // CRC-16/MCRF4XX of "123456789" is 0x6F91 (the standard check value); MAVLink then adds CRC_EXTRA.
        ushort crc = 0xFFFF;
        foreach (var b in "123456789"u8)
        {
            var tmp = (byte)(b ^ (byte)(crc & 0xFF));
            tmp ^= (byte)(tmp << 4);
            crc = (ushort)((crc >> 8) ^ (tmp << 8) ^ (tmp << 3) ^ (tmp >> 4));
        }

        Assert.Equal(0x6F91, crc);
        var frame = Bytes(HeartbeatV2);
        Assert.Equal(BitConverter.ToUInt16(frame, frame.Length - 2), MavlinkDecoder.Crc(frame.AsSpan(1, frame.Length - 3), 50));
    }

    private static (List<TelemetrySample> Samples, List<DecodeProblem> Problems, int Consumed, int Total) Decode(params string[] frames) =>
        Decode(new MavlinkDecoder(), frames);

    private static (List<TelemetrySample> Samples, List<DecodeProblem> Problems, int Consumed, int Total) Decode(MavlinkDecoder decoder, params string[] frames) =>
        Decode(decoder, Bytes(frames));

    private static (List<TelemetrySample> Samples, List<DecodeProblem> Problems, int Consumed, int Total) Decode(byte[] bytes) =>
        Decode(new MavlinkDecoder(), bytes);

    private static (List<TelemetrySample> Samples, List<DecodeProblem> Problems, int Consumed, int Total) Decode(MavlinkDecoder decoder, byte[] bytes)
    {
        var events = new List<DecodeEvent>();
        var consumed = decoder.Decode(bytes, Received, events);
        return (
            events.Where(e => e.Sample is not null).Select(e => e.Sample!).ToList(),
            events.Where(e => e.Problem is not null).Select(e => e.Problem!.Value).ToList(),
            consumed,
            bytes.Length);
    }

    private static byte[] Bytes(params string[] hex) => [.. hex.SelectMany(Convert.FromHexString)];

    /// <summary>Changes a MAVLink 2 frame's incompatibility flags, recomputes its checksum and optionally appends a (dummy) signature.</summary>
    private static byte[] Resign(byte[] frame, byte incompatFlags, byte crcExtra, bool appendSignature)
    {
        var body = frame[..^2];
        body[2] = incompatFlags;
        var crc = MavlinkDecoder.Crc(body.AsSpan(1), crcExtra);
        var result = body.Concat(BitConverter.GetBytes(crc));
        return appendSignature ? [.. result, .. new byte[MavlinkDecoder.SignatureLength]] : [.. result];
    }

    /// <summary>A MAVLink 2 frame from system 1, component 1.</summary>
    private static byte[] Frame(uint messageId, byte[] payload, byte crcExtra)
    {
        var body = new byte[] { MavlinkDecoder.StxV2, (byte)payload.Length, 0, 0, 7, 1, 1, (byte)messageId, (byte)(messageId >> 8), (byte)(messageId >> 16) }.Concat(payload).ToArray();
        var crc = MavlinkDecoder.Crc(body.AsSpan(1), crcExtra);
        return [.. body, .. BitConverter.GetBytes(crc)];
    }
}

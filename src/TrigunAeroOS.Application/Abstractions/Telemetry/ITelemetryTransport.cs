using TrigunAeroOS.Domain.Telemetry;

namespace TrigunAeroOS.Application.Abstractions.Telemetry;

/// <summary>
/// A receive-only byte source (VEH-002: transport kept separate from protocol). There is
/// deliberately no write method: no code path in this build can send anything to a vehicle,
/// and replay sources can never issue commands (blueprint 11.2). An architecture test keeps it so.
/// </summary>
public interface ITelemetryTransport : IAsyncDisposable
{
    /// <summary>Short description for diagnostics, without secrets or full paths.</summary>
    string Description { get; }

    Task OpenAsync(CancellationToken cancellationToken);

    /// <summary>Reads available bytes. Returns 0 at a normal end of stream (end of a replay file).
    /// Throws <see cref="IOException"/> when the link is lost.</summary>
    ValueTask<int> ReadAsync(Memory<byte> buffer, CancellationToken cancellationToken);
}

/// <summary>Kinds of transport this build can open. Serial and Udp carry MAVLink and are receive-only (ADR-0017).</summary>
public enum TransportKind
{
    Simulator,
    Replay,

    /// <summary>A serial port: USB telemetry radio or the flight controller's USB port.</summary>
    Serial,

    /// <summary>UDP datagrams received on a local port.</summary>
    Udp,
}

/// <summary>
/// What to connect to. For Replay, <see cref="ReplayFileName"/> is a file name inside the managed
/// Flights folder. For Serial, <see cref="SerialPort"/> and <see cref="BaudRate"/>; for Udp,
/// <see cref="UdpPort"/> (the local port to listen on).
/// </summary>
public sealed record TransportProfile(
    TransportKind Kind,
    string? SimulatorScenario = null,
    string? ReplayFileName = null,
    string? SerialPort = null,
    int? BaudRate = null,
    int? UdpPort = null);

/// <summary>Lists what the connection screen can offer.</summary>
public interface ITelemetrySourceCatalog
{
    /// <summary>Serial ports present on this PC now.</summary>
    IReadOnlyList<string> SerialPorts();
}

/// <summary>
/// A transport plus the decoder for the protocol it carries. <paramref name="HistoricalTimestamps"/>
/// is true for replays: their sender times are in the past by design, so they are kept for the
/// record but not used to judge freshness.
/// </summary>
public sealed record TelemetryChannel(ITelemetryTransport Transport, ITelemetryDecoder Decoder, bool HistoricalTimestamps = false);

/// <summary>Builds transports, enforcing the configured allow-list and path confinement.</summary>
public interface ITelemetryChannelFactory
{
    TelemetryChannel Create(TransportProfile profile);
}

/// <summary>Problems found while decoding a byte stream. Counted, never fatal.</summary>
public enum DecodeProblem
{
    /// <summary>Bytes that did not start a frame were skipped to find the next one.</summary>
    SkippedBytes,
    BadChecksum,
    Oversized,
    UnsupportedVersion,
    UnsupportedMessage,

    /// <summary>The frame was well formed, but its payload did not match the message's layout.</summary>
    Malformed,
}

/// <summary>One decoder output: a normalised sample, or a problem.</summary>
public sealed record DecodeEvent(TelemetrySample? Sample, DecodeProblem? Problem)
{
    public static DecodeEvent Of(TelemetrySample sample) => new(sample, null);

    public static DecodeEvent Of(DecodeProblem problem) => new(null, problem);
}

/// <summary>
/// The protocol parser boundary (TEL-001, TEL-003). An adapter parses only its documented
/// format, enforces frame size limits, and maps messages onto <see cref="TelemetrySample"/>.
/// Nothing outside the adapter sees protocol-specific types.
/// </summary>
public interface ITelemetryDecoder
{
    /// <summary>For example "trigun-sim/1".</summary>
    string ProtocolId { get; }

    /// <summary>Largest possible frame. The reader's buffer is a small multiple of this.</summary>
    int MaxFrameLength { get; }

    /// <summary>Sequence numbers wrap at this value; 0 when the protocol has none.</summary>
    int SequenceModulo { get; }

    /// <summary>
    /// Decodes every complete frame at the start of <paramref name="buffer"/> and returns how many
    /// bytes were consumed. A partial frame at the end is left for the next call. Must make
    /// progress whenever the buffer holds at least <see cref="MaxFrameLength"/> bytes.
    /// </summary>
    int Decode(ReadOnlySpan<byte> buffer, DateTimeOffset receivedAtUtc, ICollection<DecodeEvent> output);
}

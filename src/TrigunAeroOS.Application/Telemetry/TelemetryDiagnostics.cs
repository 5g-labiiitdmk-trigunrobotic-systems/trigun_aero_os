using TrigunAeroOS.Application.Abstractions.Telemetry;

namespace TrigunAeroOS.Application.Telemetry;

/// <summary>Counters for the pipeline (blueprint 7.1 step 10, section 16). Safe to read from any thread.</summary>
public sealed class TelemetryDiagnostics
{
    private long _bytes;
    private long _samples;
    private long _invalidFields;
    private long _staleTimestamps;
    private long _futureTimestamps;
    private long _sequenceGaps;
    private long _duplicatesOrOutOfOrder;
    private long _subscriberDrops;
    private long _bufferOverflows;
    private long _readTimeouts;
    private long _reconnects;
    private readonly long[] _problems = new long[Enum.GetValues<DecodeProblem>().Length];

    public void AddBytes(int count) => Interlocked.Add(ref _bytes, count);

    public void Sample() => Interlocked.Increment(ref _samples);

    public void InvalidFields(int count) => Interlocked.Add(ref _invalidFields, count);

    public void StaleTimestamp() => Interlocked.Increment(ref _staleTimestamps);

    public void FutureTimestamp() => Interlocked.Increment(ref _futureTimestamps);

    public void SequenceGap(long missing) => Interlocked.Add(ref _sequenceGaps, missing);

    public void DuplicateOrOutOfOrder() => Interlocked.Increment(ref _duplicatesOrOutOfOrder);

    public void SubscriberDrop() => Interlocked.Increment(ref _subscriberDrops);

    public void BufferOverflow() => Interlocked.Increment(ref _bufferOverflows);

    public void ReadTimeout() => Interlocked.Increment(ref _readTimeouts);

    public void Reconnect() => Interlocked.Increment(ref _reconnects);

    public void Problem(DecodeProblem problem) => Interlocked.Increment(ref _problems[(int)problem]);

    public TelemetryCounters Read() => new(
        Interlocked.Read(ref _bytes),
        Interlocked.Read(ref _samples),
        Interlocked.Read(ref _invalidFields),
        Interlocked.Read(ref _staleTimestamps),
        Interlocked.Read(ref _futureTimestamps),
        Interlocked.Read(ref _sequenceGaps),
        Interlocked.Read(ref _duplicatesOrOutOfOrder),
        Interlocked.Read(ref _subscriberDrops),
        Interlocked.Read(ref _bufferOverflows),
        Interlocked.Read(ref _readTimeouts),
        Interlocked.Read(ref _reconnects),
        Enum.GetValues<DecodeProblem>().ToDictionary(p => p, p => Interlocked.Read(ref _problems[(int)p])));
}

public sealed record TelemetryCounters(
    long Bytes,
    long Samples,
    long InvalidFields,
    long StaleTimestamps,
    long FutureTimestamps,
    long SequenceGaps,
    long DuplicatesOrOutOfOrder,
    long SubscriberDrops,
    long BufferOverflows,
    long ReadTimeouts,
    long Reconnects,
    IReadOnlyDictionary<DecodeProblem, long> DecodeProblems);

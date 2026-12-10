namespace TrigunAeroOS.Application.Settings;

/// <summary>Flight recording (blueprint 7.6). All values are provisional defaults (ADR-0011).</summary>
public sealed class RecordingSettings
{
    /// <summary>Samples held in memory while the writer catches up. When full, the oldest are dropped and counted.</summary>
    public int QueueCapacity { get; set; } = 8_192;

    /// <summary>Most records written in one transaction.</summary>
    public int BatchSize { get; set; } = 250;

    /// <summary>Longest time a received sample waits before it is written: the checkpoint interval.</summary>
    public int FlushIntervalMilliseconds { get; set; } = 1_000;

    /// <summary>How long an orderly stop waits for the last records to be written.</summary>
    public int StopFlushTimeoutSeconds { get; set; } = 10;

    /// <summary>Extra attempts for a batch when the database is busy, on top of SQLite's own 5 s wait.</summary>
    public int BusyRetries { get; set; } = 3;
}

/// <summary>Video provider boundary (blueprint 7.8). Prototype only; no codec is shipped.</summary>
public sealed class VideoSettings
{
    /// <summary>Providers that may be opened. This build has only the synthetic test pattern.</summary>
    public List<string> AllowedProviders { get; set; } = ["TestPattern"];

    /// <summary>Decoded frames held for display. When full, the oldest frame is dropped and counted.</summary>
    public int FrameQueueCapacity { get; set; } = 8;

    /// <summary>A stream with no frame for this long is reported as stalled.</summary>
    public int StallAfterMilliseconds { get; set; } = 2_000;

    /// <summary>VID-003: recording happens only when this is true and the provider supports it.</summary>
    public bool RecordingEnabled { get; set; }
}

/// <summary>Diagnostics thresholds.</summary>
public sealed class DiagnosticsSettings
{
    /// <summary>Free space on the data drive below which diagnostics warn.</summary>
    public int LowDiskWarningMegabytes { get; set; } = 1_024;
}

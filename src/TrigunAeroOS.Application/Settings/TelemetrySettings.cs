namespace TrigunAeroOS.Application.Settings;

/// <summary>Telemetry and transport settings (blueprint 7.1 to 7.3, 11.2 network safety).</summary>
public sealed class TelemetrySettings
{
    public const int MinStaleMilliseconds = 100;
    public const int MaxStaleMilliseconds = 60_000;

    /// <summary>
    /// Transports this installation may open. Only the kinds built so far can be listed:
    /// <c>Simulator</c> and <c>Replay</c>. Serial and network transports need an approved
    /// protocol first (ADR-0006 item 3).
    /// </summary>
    public List<string> AllowedTransports { get; set; } = ["Simulator", "Replay"];

    /// <summary>
    /// A field older than this is shown as Stale. A display rule, not a flight limit; provisional
    /// default until the owner sets one per vehicle family.
    /// </summary>
    public int StaleAfterMilliseconds { get; set; } = 2_000;

    /// <summary>Per-field overrides of <see cref="StaleAfterMilliseconds"/>, keyed by field name (for example "BatteryVoltage").</summary>
    public Dictionary<string, int> StaleAfterMillisecondsByField { get; set; } = [];

    /// <summary>No bytes for this long marks the connection Degraded; three in a row counts as a lost link.</summary>
    public int ReadTimeoutMilliseconds { get; set; } = 3_000;

    /// <summary>Automatic reconnection attempts after a lost link before giving up (Faulted).</summary>
    public int MaxReconnectAttempts { get; set; } = 5;

    /// <summary>Samples buffered per subscriber before the oldest are dropped (and counted).</summary>
    public int SubscriberQueueCapacity { get; set; } = 1_024;
}

/// <summary>Map and GIS import settings (GIS-003).</summary>
public sealed class GisSettings
{
    public const int MaxAllowedImportMegabytes = 1_024;

    /// <summary>Largest file accepted for import.</summary>
    public int MaxImportMegabytes { get; set; } = 50;

    /// <summary>Largest number of features in one layer.</summary>
    public int MaxFeatures { get; set; } = 100_000;
}

/// <summary>Names of the built-in simulator scenarios (VEH-006).</summary>
public static class SimulatorScenarios
{
    /// <summary>A vehicle flying a steady circle with clean telemetry.</summary>
    public const string SampleVehicle = "SampleVehicle";

    /// <summary>The same flight with malformed, oversized, unknown, out-of-range and stale frames mixed in.</summary>
    public const string FaultInjection = "FaultInjection";

    public static IReadOnlyList<string> All { get; } = [SampleVehicle, FaultInjection];
}

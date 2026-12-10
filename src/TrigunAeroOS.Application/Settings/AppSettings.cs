namespace TrigunAeroOS.Application.Settings;

/// <summary>
/// Non-secret application settings bound from the <c>TrigunAeroOS</c> configuration section.
/// Secrets never belong here; they go to the OS-protected store (blueprint 10.2).
/// </summary>
public sealed class AppSettings
{
    public const string SectionName = "TrigunAeroOS";

    /// <summary>
    /// Root folder for application data. Empty means the default: <c>%ProgramData%\TrigunAeroOS</c>
    /// in Production and <c>./data</c> under the working directory in Development (ADR-0007).
    /// </summary>
    public string DataDirectory { get; set; } = string.Empty;

    /// <summary>
    /// SQLite database file, relative to <see cref="DataDirectory"/>. It must stay inside the data
    /// directory (SEC-005), so absolute paths and <c>..</c> segments are rejected.
    /// </summary>
    public string DatabasePath { get; set; } = string.Empty;

    /// <summary>Days of log files to keep. Logs are diagnostics, not flight records.</summary>
    public int LogRetentionDays { get; set; } = 31;

    /// <summary>Session timing.</summary>
    public SecuritySettings Security { get; set; } = new();

    /// <summary>Telemetry pipeline and transports.</summary>
    public TelemetrySettings Telemetry { get; set; } = new();

    /// <summary>Map import limits.</summary>
    public GisSettings Gis { get; set; } = new();

    public RecordingSettings Recording { get; set; } = new();

    public VideoSettings Video { get; set; } = new();

    public DiagnosticsSettings Diagnostics { get; set; } = new();

    /// <summary>Simulator settings for development and automated tests. No real vehicle is involved.</summary>
    public SimulatorSettings Simulator { get; set; } = new();
}

/// <summary>Development simulator settings (VEH-006).</summary>
public sealed class SimulatorSettings
{
    public bool Enabled { get; set; }

    public string Profile { get; set; } = string.Empty;
}

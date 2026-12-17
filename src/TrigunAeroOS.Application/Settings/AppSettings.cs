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

    /// <summary>Street-map tiles (ADR-0018).</summary>
    public MapTileSettings MapTiles { get; set; } = new();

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

/// <summary>
/// Street-map tiles (ADR-0018). The defaults use OpenStreetMap's public tile server, whose usage
/// policy (https://operations.osmfoundation.org/policies/tiles/) this follows: a clear
/// User-Agent, at most two downloads at a time, cached tiles reused while fresh, no bulk
/// download, and the credit shown on the map. Point <see cref="UrlTemplate"/> at another provider
/// (for example a paid one that allows downloading an area for offline use) to change source.
/// </summary>
public sealed class MapTileSettings
{
    /// <summary>Show the Street layer. Turn off to keep the app from contacting any tile server.</summary>
    public bool Enabled { get; set; } = true;

    /// <summary>Tile address with {z}, {x} and {y}. Must be https.</summary>
    public string UrlTemplate { get; set; } = "https://tile.openstreetmap.org/{z}/{x}/{y}.png";

    public string Attribution { get; set; } = "© OpenStreetMap contributors";

    public string AttributionUrl { get; set; } = "https://www.openstreetmap.org/copyright";

    /// <summary>Highest zoom the server offers (19 for OpenStreetMap).</summary>
    public int MaxZoom { get; set; } = 19;

    /// <summary>Downloads at the same time. OpenStreetMap allows at most 2.</summary>
    public int MaxConcurrentDownloads { get; set; } = 2;

    /// <summary>How long a tile counts as fresh when the server says nothing (the server's own cache headers win).</summary>
    public int DefaultCacheDays { get; set; } = 7;

    /// <summary>Largest size of the tile cache on disk; the least recently saved tiles go first.</summary>
    public int MaxCacheMegabytes { get; set; } = 500;

    /// <summary>Optional contact (an e-mail or web address) added to the User-Agent, as tile servers ask.</summary>
    public string Contact { get; set; } = string.Empty;
}

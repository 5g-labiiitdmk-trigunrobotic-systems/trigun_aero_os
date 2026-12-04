namespace TrigunAeroOS.Application.Settings;

/// <summary>
/// Non-secret application settings bound from the <c>TrigunAeroOS</c> configuration section.
/// Secrets never belong here; they go to the OS-protected store (blueprint 10.2).
/// </summary>
public sealed class AppSettings
{
    public const string SectionName = "TrigunAeroOS";

    /// <summary>Path of the local SQLite database. Relative paths resolve against the data directory (Phase 2).</summary>
    public string DatabasePath { get; set; } = string.Empty;

    /// <summary>Simulator settings for development and automated tests. No real vehicle is involved.</summary>
    public SimulatorSettings Simulator { get; set; } = new();
}

/// <summary>Development simulator settings (VEH-006).</summary>
public sealed class SimulatorSettings
{
    public bool Enabled { get; set; }

    public string Profile { get; set; } = string.Empty;
}

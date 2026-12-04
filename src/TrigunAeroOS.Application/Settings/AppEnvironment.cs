namespace TrigunAeroOS.Application.Settings;

/// <summary>
/// Known runtime environments. Anything unrecognised is treated as <see cref="Production"/>,
/// the most restrictive choice (ADR-0004).
/// </summary>
public enum AppEnvironment
{
    Production = 0,
    Development = 1,
}

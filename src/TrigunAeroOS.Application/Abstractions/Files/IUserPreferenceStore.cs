namespace TrigunAeroOS.Application.Abstractions.Files;

/// <summary>
/// Small display choices that belong to one Windows user rather than to the whole station, such
/// as the colour theme. Values are short strings; a missing or unreadable store reads as empty,
/// because a lost preference must never stop the application from starting.
/// </summary>
public interface IUserPreferenceStore
{
    /// <summary>The stored value, or null when there is none.</summary>
    string? Read(string key);

    /// <summary>Stores the value. Returns false when it could not be written (the choice then lasts until exit).</summary>
    bool Write(string key, string value);
}

/// <summary>Preference keys, so screens and tests agree on the spelling.</summary>
public static class UserPreferenceKeys
{
    /// <summary>"Dark", "Light" or "System".</summary>
    public const string Theme = "Theme";

    /// <summary>"Expanded" or "Collapsed".</summary>
    public const string NavigationRail = "NavigationRail";

    /// <summary>"Street" or "Plain" (ADR-0018).</summary>
    public const string MapLayer = "MapLayer";
}

using Microsoft.Extensions.Options;

namespace TrigunAeroOS.Application.Settings;

/// <summary>
/// Validates <see cref="AppSettings"/> at startup so the application fails with a clear, safe
/// message instead of running with a broken configuration (blueprint 10.1).
/// Error messages name the setting but never echo its value.
/// </summary>
public sealed class AppSettingsValidator : IValidateOptions<AppSettings>
{
    private const int MaxPathLength = 260;
    private const int MaxLogRetentionDays = 3650;

    public ValidateOptionsResult Validate(string? name, AppSettings options)
    {
        ArgumentNullException.ThrowIfNull(options);

        var failures = new List<string>();

        if (!string.IsNullOrWhiteSpace(options.DataDirectory) && !IsWellFormedPath(options.DataDirectory))
        {
            failures.Add($"{AppSettings.SectionName}:{nameof(AppSettings.DataDirectory)} is not a valid path.");
        }

        if (string.IsNullOrWhiteSpace(options.DatabasePath))
        {
            failures.Add($"{AppSettings.SectionName}:{nameof(AppSettings.DatabasePath)} is required.");
        }
        else if (!IsWellFormedPath(options.DatabasePath))
        {
            failures.Add($"{AppSettings.SectionName}:{nameof(AppSettings.DatabasePath)} is not a valid path.");
        }
        else if (!IsConfinedRelativePath(options.DatabasePath))
        {
            failures.Add($"{AppSettings.SectionName}:{nameof(AppSettings.DatabasePath)} must be a relative path inside the data directory, without '..'.");
        }

        if (options.LogRetentionDays is < 1 or > MaxLogRetentionDays)
        {
            failures.Add($"{AppSettings.SectionName}:{nameof(AppSettings.LogRetentionDays)} must be between 1 and {MaxLogRetentionDays}.");
        }

        var security = options.Security ?? new SecuritySettings();
        if (security.IdleTimeoutMinutes is < SecuritySettings.MinIdleMinutes or > SecuritySettings.MaxIdleMinutes)
        {
            failures.Add($"{AppSettings.SectionName}:Security:IdleTimeoutMinutes must be between {SecuritySettings.MinIdleMinutes} and {SecuritySettings.MaxIdleMinutes}.");
        }

        if (security.AbsoluteSessionHours is < SecuritySettings.MinAbsoluteHours or > SecuritySettings.MaxAbsoluteHours)
        {
            failures.Add($"{AppSettings.SectionName}:Security:AbsoluteSessionHours must be between {SecuritySettings.MinAbsoluteHours} and {SecuritySettings.MaxAbsoluteHours}.");
        }
        else if (security.IdleTimeoutMinutes > security.AbsoluteSessionHours * 60)
        {
            failures.Add($"{AppSettings.SectionName}:Security:IdleTimeoutMinutes must not exceed the absolute session length.");
        }

        if (options.Simulator.Enabled && string.IsNullOrWhiteSpace(options.Simulator.Profile))
        {
            failures.Add($"{AppSettings.SectionName}:Simulator:Profile is required when the simulator is enabled.");
        }

        return failures.Count == 0
            ? ValidateOptionsResult.Success
            : ValidateOptionsResult.Fail(failures);
    }

    private static bool IsWellFormedPath(string path) =>
        path.Length <= MaxPathLength
        && path.IndexOfAny(Path.GetInvalidPathChars()) < 0
        && !path.Contains('\0', StringComparison.Ordinal);

    /// <summary>True for a relative path with no root, drive, UNC prefix or <c>..</c> segment.</summary>
    internal static bool IsConfinedRelativePath(string path)
    {
        if (Path.IsPathRooted(path) || path.StartsWith('\\') || path.StartsWith('/') || path.Contains(':', StringComparison.Ordinal))
        {
            return false;
        }

        var segments = path.Split(['/', '\\'], StringSplitOptions.RemoveEmptyEntries);
        return segments.Length > 0 && segments.All(s => s != "..");
    }
}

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

    public ValidateOptionsResult Validate(string? name, AppSettings options)
    {
        ArgumentNullException.ThrowIfNull(options);

        var failures = new List<string>();

        if (string.IsNullOrWhiteSpace(options.DatabasePath))
        {
            failures.Add($"{AppSettings.SectionName}:{nameof(AppSettings.DatabasePath)} is required.");
        }
        else if (options.DatabasePath.Length > MaxPathLength
                 || options.DatabasePath.IndexOfAny(Path.GetInvalidPathChars()) >= 0
                 || options.DatabasePath.Contains('\0', StringComparison.Ordinal))
        {
            failures.Add($"{AppSettings.SectionName}:{nameof(AppSettings.DatabasePath)} is not a valid path.");
        }

        if (options.Simulator.Enabled && string.IsNullOrWhiteSpace(options.Simulator.Profile))
        {
            failures.Add($"{AppSettings.SectionName}:Simulator:Profile is required when the simulator is enabled.");
        }

        return failures.Count == 0
            ? ValidateOptionsResult.Success
            : ValidateOptionsResult.Fail(failures);
    }
}

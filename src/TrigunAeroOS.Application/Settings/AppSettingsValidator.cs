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

        if (!Enum.IsDefined(security.SignInMode))
        {
            failures.Add($"{AppSettings.SectionName}:Security:SignInMode must be Password or Automatic.");
        }

        if (options.Simulator.Enabled && string.IsNullOrWhiteSpace(options.Simulator.Profile))
        {
            failures.Add($"{AppSettings.SectionName}:Simulator:Profile is required when the simulator is enabled.");
        }
        else if (options.Simulator.Enabled && !SimulatorScenarios.All.Contains(options.Simulator.Profile, StringComparer.OrdinalIgnoreCase))
        {
            failures.Add($"{AppSettings.SectionName}:Simulator:Profile must be one of: {string.Join(", ", SimulatorScenarios.All)}.");
        }

        ValidateTelemetry(options.Telemetry ?? new TelemetrySettings(), failures);
        ValidateFlightData(options, failures);

        var tiles = options.MapTiles ?? new MapTileSettings();
        if (tiles.Enabled)
        {
            var template = tiles.UrlTemplate ?? string.Empty;
            if (!Uri.TryCreate(template.Replace("{z}", "0", StringComparison.Ordinal).Replace("{x}", "0", StringComparison.Ordinal).Replace("{y}", "0", StringComparison.Ordinal), UriKind.Absolute, out var tileUri)
                || tileUri.Scheme != Uri.UriSchemeHttps
                || !template.Contains("{z}", StringComparison.Ordinal) || !template.Contains("{x}", StringComparison.Ordinal) || !template.Contains("{y}", StringComparison.Ordinal))
            {
                failures.Add($"{AppSettings.SectionName}:MapTiles:UrlTemplate must be an https address containing {{z}}, {{x}} and {{y}}.");
            }

            if (string.IsNullOrWhiteSpace(tiles.Attribution))
            {
                failures.Add($"{AppSettings.SectionName}:MapTiles:Attribution must name the map data source; most tile servers require the credit.");
            }

            if (tiles.MaxZoom is < 1 or > 22)
            {
                failures.Add($"{AppSettings.SectionName}:MapTiles:MaxZoom must be between 1 and 22.");
            }

            if (tiles.MaxConcurrentDownloads is < 1 or > 4)
            {
                failures.Add($"{AppSettings.SectionName}:MapTiles:MaxConcurrentDownloads must be between 1 and 4 (OpenStreetMap allows 2).");
            }

            if (tiles.DefaultCacheDays is < 1 or > 365)
            {
                failures.Add($"{AppSettings.SectionName}:MapTiles:DefaultCacheDays must be between 1 and 365.");
            }

            if (tiles.MaxCacheMegabytes is < 10 or > 100_000)
            {
                failures.Add($"{AppSettings.SectionName}:MapTiles:MaxCacheMegabytes must be between 10 and 100000.");
            }
        }

        var gis = options.Gis ?? new GisSettings();
        if (gis.MaxImportMegabytes is < 1 or > GisSettings.MaxAllowedImportMegabytes)
        {
            failures.Add($"{AppSettings.SectionName}:Gis:MaxImportMegabytes must be between 1 and {GisSettings.MaxAllowedImportMegabytes}.");
        }

        if (gis.MaxFeatures is < 1 or > 10_000_000)
        {
            failures.Add($"{AppSettings.SectionName}:Gis:MaxFeatures must be between 1 and 10000000.");
        }

        return failures.Count == 0
            ? ValidateOptionsResult.Success
            : ValidateOptionsResult.Fail(failures);
    }

    private static void ValidateTelemetry(TelemetrySettings telemetry, List<string> failures)
    {
        const string prefix = AppSettings.SectionName + ":Telemetry:";
        var known = Enum.GetNames<Abstractions.Telemetry.TransportKind>();
        foreach (var transport in telemetry.AllowedTransports ?? [])
        {
            if (!known.Contains(transport, StringComparer.OrdinalIgnoreCase))
            {
                failures.Add($"{prefix}AllowedTransports may only list {string.Join(", ", known)}.");
                break;
            }
        }

        if (!System.Net.IPAddress.TryParse(telemetry.UdpBindAddress ?? string.Empty, out _))
        {
            failures.Add($"{prefix}UdpBindAddress must be an IP address, for example 0.0.0.0 or 127.0.0.1.");
        }

        if (telemetry.StaleAfterMilliseconds is < TelemetrySettings.MinStaleMilliseconds or > TelemetrySettings.MaxStaleMilliseconds)
        {
            failures.Add($"{prefix}StaleAfterMilliseconds must be between {TelemetrySettings.MinStaleMilliseconds} and {TelemetrySettings.MaxStaleMilliseconds}.");
        }

        foreach (var (field, value) in telemetry.StaleAfterMillisecondsByField ?? [])
        {
            if (!Enum.GetNames<Domain.Telemetry.TelemetryField>().Contains(field, StringComparer.Ordinal))
            {
                failures.Add($"{prefix}StaleAfterMillisecondsByField contains an unknown field name.");
            }
            else if (value is < TelemetrySettings.MinStaleMilliseconds or > TelemetrySettings.MaxStaleMilliseconds)
            {
                failures.Add($"{prefix}StaleAfterMillisecondsByField:{field} must be between {TelemetrySettings.MinStaleMilliseconds} and {TelemetrySettings.MaxStaleMilliseconds}.");
            }
        }

        if (telemetry.ReadTimeoutMilliseconds is < 100 or > 60_000)
        {
            failures.Add($"{prefix}ReadTimeoutMilliseconds must be between 100 and 60000.");
        }

        if (telemetry.MaxReconnectAttempts is < 0 or > 100)
        {
            failures.Add($"{prefix}MaxReconnectAttempts must be between 0 and 100.");
        }

        if (telemetry.SubscriberQueueCapacity is < 16 or > 1_000_000)
        {
            failures.Add($"{prefix}SubscriberQueueCapacity must be between 16 and 1000000.");
        }
    }

    private static void ValidateFlightData(AppSettings options, List<string> failures)
    {
        const string prefix = AppSettings.SectionName + ":";
        var recording = options.Recording ?? new RecordingSettings();
        Range(failures, prefix + "Recording:QueueCapacity", recording.QueueCapacity, 64, 1_000_000);
        Range(failures, prefix + "Recording:BatchSize", recording.BatchSize, 1, 10_000);
        Range(failures, prefix + "Recording:FlushIntervalMilliseconds", recording.FlushIntervalMilliseconds, 50, 60_000);
        Range(failures, prefix + "Recording:StopFlushTimeoutSeconds", recording.StopFlushTimeoutSeconds, 1, 300);
        Range(failures, prefix + "Recording:BusyRetries", recording.BusyRetries, 0, 20);
        if (recording.BatchSize > recording.QueueCapacity)
        {
            failures.Add(prefix + "Recording:BatchSize must not exceed Recording:QueueCapacity.");
        }

        var video = options.Video ?? new VideoSettings();
        if ((video.AllowedProviders ?? []).Any(p => !string.Equals(p, "TestPattern", StringComparison.Ordinal)))
        {
            failures.Add(prefix + "Video:AllowedProviders may only list TestPattern in this build.");
        }

        Range(failures, prefix + "Video:FrameQueueCapacity", video.FrameQueueCapacity, 1, 120);
        Range(failures, prefix + "Video:StallAfterMilliseconds", video.StallAfterMilliseconds, 100, 60_000);

        Range(failures, prefix + "Diagnostics:LowDiskWarningMegabytes", (options.Diagnostics ?? new DiagnosticsSettings()).LowDiskWarningMegabytes, 0, 1_000_000);
    }

    private static void Range(List<string> failures, string key, int value, int min, int max)
    {
        if (value < min || value > max)
        {
            failures.Add($"{key} must be between {min} and {max}.");
        }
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

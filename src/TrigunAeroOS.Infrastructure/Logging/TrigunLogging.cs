using Microsoft.Extensions.Configuration;
using Serilog;
using Serilog.Events;
using Serilog.Formatting.Compact;
using TrigunAeroOS.Infrastructure.FileStorage;

namespace TrigunAeroOS.Infrastructure.Logging;

/// <summary>
/// Structured file logging (APP-004, blueprint 16). Logs are compact JSON (CLEF) with UTC
/// timestamps, one file per day under <c>Logs\</c>, kept for a configurable number of days.
/// Only messages written through structured templates are logged; never pass secrets as properties.
/// </summary>
public static class TrigunLogging
{
    public const string FileNamePattern = "trigun-aeroos-.clef";

    public static Serilog.ILogger CreateLogger(AppDataPaths paths, IConfiguration configuration, int retentionDays, string environmentName)
    {
        ArgumentNullException.ThrowIfNull(paths);
        ArgumentNullException.ThrowIfNull(configuration);

        Directory.CreateDirectory(paths.Logs);

        return new LoggerConfiguration()
            .MinimumLevel.Is(ParseLevel(configuration["Logging:LogLevel:Default"], LogEventLevel.Information))
            .MinimumLevel.Override("Microsoft", ParseLevel(configuration["Logging:LogLevel:Microsoft"], LogEventLevel.Warning))
            .Enrich.FromLogContext()
            .Enrich.With(new SensitivePropertyMasker())
            .Enrich.WithProperty("Environment", environmentName)
            .Enrich.WithProperty("ProcessId", Environment.ProcessId)
            .WriteTo.File(
                new CompactJsonFormatter(),
                Path.Combine(paths.Logs, FileNamePattern),
                rollingInterval: RollingInterval.Day,
                retainedFileCountLimit: retentionDays,
                fileSizeLimitBytes: 50 * 1024 * 1024,
                rollOnFileSizeLimit: true,
                shared: false,
                flushToDiskInterval: TimeSpan.FromSeconds(2))
            .CreateLogger();
    }

    /// <summary>Maps Microsoft.Extensions.Logging level names to Serilog levels.</summary>
    internal static LogEventLevel ParseLevel(string? value, LogEventLevel fallback) =>
        value?.Trim().ToUpperInvariant() switch
        {
            "TRACE" => LogEventLevel.Verbose,
            "DEBUG" => LogEventLevel.Debug,
            "INFORMATION" => LogEventLevel.Information,
            "WARNING" => LogEventLevel.Warning,
            "ERROR" => LogEventLevel.Error,
            "CRITICAL" or "NONE" => LogEventLevel.Fatal,
            _ => fallback,
        };
}

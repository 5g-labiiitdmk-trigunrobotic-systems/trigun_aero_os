using System.Collections;
using Microsoft.Extensions.Configuration;
using TrigunAeroOS.Application.Settings;

namespace TrigunAeroOS.Infrastructure.Configuration;

/// <summary>
/// Builds layered configuration in the order set by blueprint 10.3 and ADR-0004:
/// <list type="number">
///   <item>Built-in safe defaults.</item>
///   <item><c>appsettings.json</c>.</item>
///   <item><c>appsettings.Development.json</c>, Development only.</item>
///   <item><c>.env</c> in the working directory, Development only.</item>
///   <item>Documented <c>APP_*</c> process environment variables.</item>
/// </list>
/// Secrets are not read from here; they come from the OS-protected store (Phase 3).
/// </summary>
public static class AppConfigurationBuilder
{
    private static readonly Dictionary<string, string?> Defaults = new(StringComparer.OrdinalIgnoreCase)
    {
        ["Logging:LogLevel:Default"] = "Information",
        ["TrigunAeroOS:Simulator:Enabled"] = "false",
    };

    /// <summary>
    /// Determines the environment from the real process environment only. A stray <c>.env</c>
    /// file must not be able to switch an installation into Development mode, so it is not
    /// consulted here. Missing or unrecognised values mean Production.
    /// </summary>
    public static AppEnvironment ResolveEnvironment(IReadOnlyDictionary<string, string> processVariables)
    {
        ArgumentNullException.ThrowIfNull(processVariables);

        return processVariables.TryGetValue(EnvironmentVariableMap.EnvironmentVariable, out var value)
               && string.Equals(value?.Trim(), nameof(AppEnvironment.Development), StringComparison.OrdinalIgnoreCase)
            ? AppEnvironment.Development
            : AppEnvironment.Production;
    }

    /// <summary>Builds configuration from the real process environment and files.</summary>
    public static IConfigurationRoot Build(string settingsDirectory, string workingDirectory, out AppEnvironment environment) =>
        Build(settingsDirectory, workingDirectory, ReadProcessEnvironment(), out environment);

    /// <summary>Builds configuration from explicit inputs. Used directly by tests.</summary>
    public static IConfigurationRoot Build(
        string settingsDirectory,
        string workingDirectory,
        IReadOnlyDictionary<string, string> processVariables,
        out AppEnvironment environment)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(settingsDirectory);
        ArgumentException.ThrowIfNullOrWhiteSpace(workingDirectory);
        ArgumentNullException.ThrowIfNull(processVariables);

        environment = ResolveEnvironment(processVariables);
        var isDevelopment = environment == AppEnvironment.Development;

        var builder = new ConfigurationBuilder()
            .AddInMemoryCollection(Defaults)
            .SetBasePath(settingsDirectory)
            .AddJsonFile("appsettings.json", optional: false, reloadOnChange: false);

        if (isDevelopment)
        {
            builder.AddJsonFile("appsettings.Development.json", optional: true, reloadOnChange: false);

            var dotEnvPath = Path.Combine(workingDirectory, ".env");
            if (File.Exists(dotEnvPath))
            {
                builder.AddInMemoryCollection(EnvironmentVariableMap.ToConfiguration(DotEnvParser.ParseFile(dotEnvPath)));
            }
        }

        builder.AddInMemoryCollection(EnvironmentVariableMap.ToConfiguration(processVariables));

        return builder.Build();
    }

    private static Dictionary<string, string> ReadProcessEnvironment()
    {
        var result = new Dictionary<string, string>(StringComparer.Ordinal);
        foreach (DictionaryEntry entry in Environment.GetEnvironmentVariables())
        {
            if (entry.Key is string key && entry.Value is string value
                && (key == EnvironmentVariableMap.EnvironmentVariable || EnvironmentVariableMap.Mappings.ContainsKey(key)))
            {
                result[key] = value;
            }
        }

        return result;
    }
}

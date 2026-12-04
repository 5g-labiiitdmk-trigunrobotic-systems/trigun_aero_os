namespace TrigunAeroOS.Infrastructure.Configuration;

/// <summary>
/// Maps the documented <c>APP_*</c> variables (see <c>.env.example</c>) to configuration keys.
/// Only listed variables are read; the rest of the process environment is ignored, so
/// unrelated variables (which may hold secrets) never enter configuration or logs.
/// </summary>
internal static class EnvironmentVariableMap
{
    public const string EnvironmentVariable = "APP_ENVIRONMENT";

    public static IReadOnlyDictionary<string, string> Mappings { get; } =
        new Dictionary<string, string>(StringComparer.Ordinal)
        {
            ["APP_LOG_LEVEL"] = "Logging:LogLevel:Default",
            ["APP_DATA_DIRECTORY"] = "TrigunAeroOS:DataDirectory",
            ["APP_DATABASE_PATH"] = "TrigunAeroOS:DatabasePath",
            ["APP_SIMULATOR_ENABLED"] = "TrigunAeroOS:Simulator:Enabled",
            ["APP_SIMULATOR_PROFILE"] = "TrigunAeroOS:Simulator:Profile",
        };

    /// <summary>Translates known variables to configuration keys and drops everything else.</summary>
    public static Dictionary<string, string?> ToConfiguration(IReadOnlyDictionary<string, string> variables)
    {
        ArgumentNullException.ThrowIfNull(variables);

        var result = new Dictionary<string, string?>(StringComparer.OrdinalIgnoreCase);
        foreach (var (variable, key) in Mappings)
        {
            if (variables.TryGetValue(variable, out var value))
            {
                result[key] = value;
            }
        }

        return result;
    }
}

using System.Text.RegularExpressions;
using Serilog.Core;
using Serilog.Events;

namespace TrigunAeroOS.Infrastructure.Logging;

/// <summary>
/// Safety net for blueprint 11.2 "Logs redact secrets" and blueprint 16 "Never log passwords,
/// access tokens, encryption keys, private keys". No log message passes such values today (the
/// Phase 8 security assessment checked every template); this masks any property whose name looks
/// sensitive, at any depth, in case a future change does.
/// </summary>
internal sealed partial class SensitivePropertyMasker : ILogEventEnricher
{
    public const string Mask = "***";

    public void Enrich(LogEvent logEvent, ILogEventPropertyFactory propertyFactory)
    {
        ArgumentNullException.ThrowIfNull(logEvent);
        foreach (var (name, value) in logEvent.Properties.ToArray())
        {
            var masked = IsSensitive(name) ? new ScalarValue(Mask) : MaskNested(value);
            if (!ReferenceEquals(masked, value))
            {
                logEvent.AddOrUpdateProperty(new LogEventProperty(name, masked));
            }
        }
    }

    internal static bool IsSensitive(string name) => SensitiveName().IsMatch(name);

    private static LogEventPropertyValue MaskNested(LogEventPropertyValue value) => value switch
    {
        StructureValue structure when structure.Properties.Any(p => IsSensitive(p.Name) || !ReferenceEquals(MaskNested(p.Value), p.Value)) =>
            new StructureValue(structure.Properties.Select(p => new LogEventProperty(p.Name, IsSensitive(p.Name) ? new ScalarValue(Mask) : MaskNested(p.Value))), structure.TypeTag),
        DictionaryValue dictionary when dictionary.Elements.Any(e => e.Key.Value is string k && IsSensitive(k)) =>
            new DictionaryValue(dictionary.Elements.Select(e => new KeyValuePair<ScalarValue, LogEventPropertyValue>(e.Key, e.Key.Value is string k && IsSensitive(k) ? new ScalarValue(Mask) : e.Value))),
        _ => value,
    };

    [GeneratedRegex("passw|pwd|secret|token|credential|private_?key|api_?key|connection_?string|hash", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex SensitiveName();
}

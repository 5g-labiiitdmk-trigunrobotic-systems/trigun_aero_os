using System.Text.Json;

namespace TrigunAeroOS.Application.Security;

/// <summary>Builds small JSON detail objects for audit events.</summary>
internal static class AuditDetails
{
    public static string Of(params (string Key, object? Value)[] fields)
    {
        var map = new Dictionary<string, object?>(StringComparer.Ordinal);
        foreach (var (key, value) in fields)
        {
            map[key] = value;
        }

        return JsonSerializer.Serialize(map);
    }
}

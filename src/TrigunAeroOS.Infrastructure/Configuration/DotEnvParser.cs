using System.Text.RegularExpressions;

namespace TrigunAeroOS.Infrastructure.Configuration;

/// <summary>
/// Minimal, strict parser for development <c>.env</c> files (blueprint 10.1).
/// Supported syntax: <c>KEY=VALUE</c> lines, blank lines and <c>#</c> comments, with optional
/// single or double quotes around the value. No variable expansion, no command substitution,
/// no multi-line values. Errors report the line number only, never the content, so a
/// malformed secret cannot leak into logs.
/// </summary>
internal static partial class DotEnvParser
{
    /// <summary>Files above this size are rejected outright.</summary>
    public const int MaxFileBytes = 64 * 1024;

    [GeneratedRegex("^[A-Z][A-Z0-9_]*$", RegexOptions.CultureInvariant)]
    private static partial Regex KeyPattern();

    public static IReadOnlyDictionary<string, string> ParseFile(string path)
    {
        var info = new FileInfo(path);
        if (info.Length > MaxFileBytes)
        {
            throw new FormatException($".env file exceeds the {MaxFileBytes} byte limit.");
        }

        return Parse(File.ReadAllText(path));
    }

    public static IReadOnlyDictionary<string, string> Parse(string content)
    {
        ArgumentNullException.ThrowIfNull(content);

        var result = new Dictionary<string, string>(StringComparer.Ordinal);
        var lines = content.Split('\n');

        for (var i = 0; i < lines.Length; i++)
        {
            var lineNumber = i + 1;
            var line = lines[i].TrimEnd('\r').Trim();

            if (line.Length == 0 || line[0] == '#')
            {
                continue;
            }

            var separator = line.IndexOf('=', StringComparison.Ordinal);
            if (separator <= 0)
            {
                throw new FormatException($".env line {lineNumber} is not in KEY=VALUE form.");
            }

            var key = line[..separator].Trim();
            if (!KeyPattern().IsMatch(key))
            {
                throw new FormatException($".env line {lineNumber} has an invalid key. Keys use A-Z, 0-9 and _.");
            }

            var value = Unquote(line[(separator + 1)..].Trim(), lineNumber);

            if (!result.TryAdd(key, value))
            {
                throw new FormatException($".env line {lineNumber} repeats a key that is already defined.");
            }
        }

        return result;
    }

    private static string Unquote(string value, int lineNumber)
    {
        if (value.Length == 0)
        {
            return value;
        }

        var first = value[0];
        if (first is '"' or '\'')
        {
            if (value.Length < 2 || value[^1] != first)
            {
                throw new FormatException($".env line {lineNumber} has an unterminated quoted value.");
            }

            return value[1..^1];
        }

        // Unquoted values may carry a trailing " # comment".
        var comment = value.IndexOf(" #", StringComparison.Ordinal);
        return comment >= 0 ? value[..comment].TrimEnd() : value;
    }
}

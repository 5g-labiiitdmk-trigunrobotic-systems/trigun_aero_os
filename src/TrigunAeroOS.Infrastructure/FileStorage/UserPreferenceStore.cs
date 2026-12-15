using System.Text.Json;
using TrigunAeroOS.Application.Abstractions.Files;

namespace TrigunAeroOS.Infrastructure.FileStorage;

/// <summary>
/// Keeps each Windows user's display preferences in one small JSON file under the data folder
/// (<c>Settings\Preferences\&lt;user&gt;.json</c>), so every file the application writes stays
/// under the one data root (ADR-0007, SEC-005) while two people on the same PC keep their own
/// theme. Reads and writes are whole-file and tolerate a damaged file by starting empty.
/// </summary>
internal sealed class UserPreferenceStore : IUserPreferenceStore
{
    private static readonly JsonSerializerOptions Options = new() { WriteIndented = true };
    private readonly object _gate = new();
    private readonly string _file;
    private Dictionary<string, string>? _values;

    public UserPreferenceStore(AppDataPaths paths)
        : this(paths, Environment.UserName)
    {
    }

    internal UserPreferenceStore(AppDataPaths paths, string userName)
    {
        ArgumentNullException.ThrowIfNull(paths);
        _file = Path.Combine(paths.Root, "Settings", "Preferences", SafeName(userName) + ".json");
    }

    internal string FilePath => _file;

    public string? Read(string key)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(key);
        lock (_gate)
        {
            return Load().TryGetValue(key, out var value) ? value : null;
        }
    }

    public bool Write(string key, string value)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(key);
        ArgumentNullException.ThrowIfNull(value);
        lock (_gate)
        {
            var values = Load();
            values[key] = value;
            try
            {
                Directory.CreateDirectory(Path.GetDirectoryName(_file)!);
                var temp = _file + ".tmp";
                File.WriteAllText(temp, JsonSerializer.Serialize(values, Options));
                File.Move(temp, _file, overwrite: true);
                return true;
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                return false;
            }
        }
    }

    private Dictionary<string, string> Load()
    {
        if (_values is not null)
        {
            return _values;
        }

        try
        {
            _values = File.Exists(_file)
                ? JsonSerializer.Deserialize<Dictionary<string, string>>(File.ReadAllText(_file)) ?? []
                : [];
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or JsonException)
        {
            _values = [];
        }

        return _values;
    }

    /// <summary>Letters, digits, '-', '_' and '.' only, so a user name can never reach outside the folder.</summary>
    internal static string SafeName(string userName)
    {
        var chars = (userName ?? string.Empty).Select(c => char.IsAsciiLetterOrDigit(c) || c is '-' or '_' ? c : '_').ToArray();
        var name = new string(chars).Trim('_');
        return name.Length == 0 ? "user" : name;
    }
}

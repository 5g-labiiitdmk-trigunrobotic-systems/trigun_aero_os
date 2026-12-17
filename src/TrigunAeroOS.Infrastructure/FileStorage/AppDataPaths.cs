using TrigunAeroOS.Application.Settings;

namespace TrigunAeroOS.Infrastructure.FileStorage;

/// <summary>
/// The managed data folders from blueprint 15.1, all under one root (ADR-0007).
/// Every file the application writes goes under <see cref="Root"/> (SEC-005).
/// </summary>
public sealed class AppDataPaths
{
    public const string ProductFolderName = "TrigunAeroOS";

    public AppDataPaths(string root, string databaseRelativePath)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(root);
        ArgumentException.ThrowIfNullOrWhiteSpace(databaseRelativePath);

        Root = Path.GetFullPath(root);
        Data = Path.Combine(Root, "Data");
        Logs = Path.Combine(Root, "Logs");
        Backups = Path.Combine(Root, "Backups");
        Flights = Path.Combine(Root, "Flights");
        Maps = Path.Combine(Root, "Maps");
        Media = Path.Combine(Root, "Media");
        FlightExports = Path.Combine(Flights, "Exports");
        DatabaseFile = ResolveInsideRoot(databaseRelativePath);
    }

    public string Root { get; }

    public string Data { get; }

    public string Logs { get; }

    public string Backups { get; }

    public string Flights { get; }

    public string Maps { get; }

    public string Media { get; }

    /// <summary>Exported flight data and checksum files, inside <see cref="Flights"/>.</summary>
    public string FlightExports { get; }

    public string DatabaseFile { get; }

    /// <summary>
    /// Picks the data root: the configured directory if set, otherwise
    /// <c>%ProgramData%\TrigunAeroOS</c> in Production or <c>./data</c> in Development.
    /// </summary>
    public static AppDataPaths FromSettings(AppSettings settings, AppEnvironment environment, string workingDirectory)
    {
        ArgumentNullException.ThrowIfNull(settings);

        string root;
        if (!string.IsNullOrWhiteSpace(settings.DataDirectory))
        {
            root = Path.IsPathRooted(settings.DataDirectory)
                ? settings.DataDirectory
                : Path.Combine(workingDirectory, settings.DataDirectory);
        }
        else if (environment == AppEnvironment.Development)
        {
            root = Path.Combine(workingDirectory, "data");
        }
        else
        {
            root = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.CommonApplicationData), ProductFolderName);
        }

        return new AppDataPaths(root, settings.DatabasePath);
    }

    /// <summary>Creates the folders if they do not exist. Permissions are set by the installer (ADR-0016).</summary>
    public void EnsureCreated()
    {
        foreach (var dir in new[] { Root, Data, Logs, Backups, Flights, FlightExports, Maps, Media })
        {
            Directory.CreateDirectory(dir);
        }

        Directory.CreateDirectory(Path.GetDirectoryName(DatabaseFile)!);
    }

    /// <summary>Resolves a relative path and refuses anything that would land outside <see cref="Root"/>.</summary>
    public string ResolveInsideRoot(string relativePath)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(relativePath);
        if (Path.IsPathRooted(relativePath))
        {
            throw new ArgumentException("Path must be relative to the data directory.", nameof(relativePath));
        }

        var full = Path.GetFullPath(Path.Combine(Root, relativePath));
        var rootWithSeparator = Root.EndsWith(Path.DirectorySeparatorChar) ? Root : Root + Path.DirectorySeparatorChar;
        var comparison = OperatingSystem.IsWindows() ? StringComparison.OrdinalIgnoreCase : StringComparison.Ordinal;

        return full.StartsWith(rootWithSeparator, comparison)
            ? full
            : throw new ArgumentException("Path must stay inside the data directory.", nameof(relativePath));
    }
}

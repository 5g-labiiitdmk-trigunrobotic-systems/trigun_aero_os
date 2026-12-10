using System.Security.Cryptography;
using TrigunAeroOS.Application.Abstractions.Files;

namespace TrigunAeroOS.Infrastructure.FileStorage;

/// <summary>
/// Confines file access to the managed folders (SEC-005, blueprint 11.2). A relative path is
/// resolved under its folder and refused if the result leaves it, if any part is a link or
/// junction (which could point elsewhere), or if it contains characters Windows treats specially.
/// Writes go to a temporary file in the same folder, are flushed to disk, and are then moved into
/// place without overwriting.
/// </summary>
internal sealed class ManagedFileStore(AppDataPaths paths) : IManagedFileStore
{
    public async Task WriteAsync(ManagedFolder folder, string relativePath, Func<Stream, CancellationToken, Task> write, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(write);
        var (root, full) = Resolve(folder, relativePath);
        Directory.CreateDirectory(Path.GetDirectoryName(full)!);
        EnsureNoLinks(root, full);
        if (File.Exists(full))
        {
            throw new IOException("A file with that name already exists; exports are never overwritten.");
        }

        var temp = full + "." + Guid.NewGuid().ToString("N") + ".tmp";
        try
        {
            await using (var stream = new FileStream(temp, FileMode.CreateNew, FileAccess.Write, FileShare.None, 64 * 1024, FileOptions.Asynchronous))
            {
                await write(stream, cancellationToken).ConfigureAwait(false);
                await stream.FlushAsync(cancellationToken).ConfigureAwait(false);
                stream.Flush(flushToDisk: true);
            }

            File.Move(temp, full, overwrite: false);
        }
        finally
        {
            if (File.Exists(temp))
            {
                File.Delete(temp);
            }
        }
    }

    public Stream? OpenRead(ManagedFolder folder, string relativePath)
    {
        var (root, full) = Resolve(folder, relativePath);
        if (!File.Exists(full))
        {
            return null;
        }

        EnsureNoLinks(root, full);
        return new FileStream(full, FileMode.Open, FileAccess.Read, FileShare.Read, 64 * 1024, FileOptions.Asynchronous | FileOptions.SequentialScan);
    }

    public async Task<ManagedFileInfo?> DescribeAsync(ManagedFolder folder, string relativePath, CancellationToken cancellationToken)
    {
        var (root, full) = Resolve(folder, relativePath);
        if (!File.Exists(full))
        {
            return null;
        }

        EnsureNoLinks(root, full);
        await using var stream = new FileStream(full, FileMode.Open, FileAccess.Read, FileShare.Read, 64 * 1024, FileOptions.Asynchronous | FileOptions.SequentialScan);
        var hash = await SHA256.HashDataAsync(stream, cancellationToken).ConfigureAwait(false);
        return new ManagedFileInfo(Path.GetRelativePath(root, full).Replace('\\', '/'), stream.Length, Convert.ToHexStringLower(hash));
    }

    private (string Root, string Full) Resolve(ManagedFolder folder, string relativePath)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(relativePath);
        var root = Path.GetFullPath(folder switch
        {
            ManagedFolder.FlightExports => paths.FlightExports,
            ManagedFolder.Media => paths.Media,
            _ => throw new ArgumentOutOfRangeException(nameof(folder)),
        });

        if (Path.IsPathRooted(relativePath) || relativePath.Contains(':', StringComparison.Ordinal)
            || relativePath.Any(char.IsControl) || relativePath.IndexOfAny(['*', '?', '"', '<', '>', '|']) >= 0)
        {
            throw new ArgumentException("The path must be a plain relative path inside the managed folder.", nameof(relativePath));
        }

        // Treat '\' as a separator on every OS, so "..\x" is refused on Linux test runs as on Windows.
        var full = Path.GetFullPath(Path.Combine(root, relativePath.Replace('\\', '/')));
        var rootWithSeparator = root.EndsWith(Path.DirectorySeparatorChar) ? root : root + Path.DirectorySeparatorChar;
        var comparison = OperatingSystem.IsWindows() ? StringComparison.OrdinalIgnoreCase : StringComparison.Ordinal;
        if (!full.StartsWith(rootWithSeparator, comparison))
        {
            throw new ArgumentException("The path must stay inside the managed folder.", nameof(relativePath));
        }

        return (root, full);
    }

    /// <summary>Refuses a path where the file or any folder between it and the root is a link.</summary>
    private static void EnsureNoLinks(string root, string full)
    {
        for (var current = full; current.Length > root.Length; current = Path.GetDirectoryName(current)!)
        {
            var info = new FileInfo(current);
            if (info.Exists || Directory.Exists(current))
            {
                if ((File.GetAttributes(current) & FileAttributes.ReparsePoint) != 0)
                {
                    throw new ArgumentException("Links and junctions are not allowed inside managed folders.");
                }
            }
        }
    }
}

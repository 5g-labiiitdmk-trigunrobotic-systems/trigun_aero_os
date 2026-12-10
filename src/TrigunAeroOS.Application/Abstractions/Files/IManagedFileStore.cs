namespace TrigunAeroOS.Application.Abstractions.Files;

/// <summary>Which managed folder a file belongs to (SEC-005). Callers never pass full paths.</summary>
public enum ManagedFolder
{
    /// <summary><c>Flights\Exports</c>: exported flight data and checksum files.</summary>
    FlightExports,

    /// <summary><c>Media</c>: video and image files linked to flight sessions.</summary>
    Media,
}

/// <summary>Facts about a stored file.</summary>
public sealed record ManagedFileInfo(string RelativePath, long SizeBytes, string Sha256);

/// <summary>
/// File access confined to the application's managed folders. Relative paths are checked so they
/// cannot leave the folder (no root, drive, "..", or link outside). Writes go to a temporary file
/// first and are moved into place only when complete, so a crash never leaves half a file under
/// the final name.
/// </summary>
public interface IManagedFileStore
{
    Task WriteAsync(ManagedFolder folder, string relativePath, Func<Stream, CancellationToken, Task> write, CancellationToken cancellationToken);

    /// <summary>Opens a file for reading, or returns null if it does not exist.</summary>
    Stream? OpenRead(ManagedFolder folder, string relativePath);

    /// <summary>Size and SHA-256 of a file as it is on disk now, or null if it does not exist.</summary>
    Task<ManagedFileInfo?> DescribeAsync(ManagedFolder folder, string relativePath, CancellationToken cancellationToken);
}

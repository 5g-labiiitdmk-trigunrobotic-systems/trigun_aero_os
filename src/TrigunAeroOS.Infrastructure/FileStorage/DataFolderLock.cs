using TrigunAeroOS.Application.Abstractions.Files;

namespace TrigunAeroOS.Infrastructure.FileStorage;

/// <summary>
/// Holds an exclusive lock on a file in the data folder for as long as the application runs, so
/// only one copy can use the shared data at a time (all Windows users share one folder,
/// ADR-0007). The operating system releases the lock if the process dies, so a crash never
/// leaves the folder locked.
/// </summary>
public sealed class DataFolderLock : IDisposable
{
    public const string FileName = "instance.lock";

    private readonly FileStream _stream;

    private DataFolderLock(FileStream stream) => _stream = stream;

    /// <summary>Takes the lock, or throws <see cref="ApplicationAlreadyRunningException"/> if another copy holds it.</summary>
    public static DataFolderLock Acquire(AppDataPaths paths)
    {
        ArgumentNullException.ThrowIfNull(paths);
        Directory.CreateDirectory(paths.Data);
        var path = Path.Combine(paths.Data, FileName);
        try
        {
            return new DataFolderLock(new FileStream(path, FileMode.OpenOrCreate, FileAccess.ReadWrite, FileShare.None, 1, FileOptions.None));
        }
        catch (IOException ex)
        {
            throw new ApplicationAlreadyRunningException(new ApplicationAlreadyRunningException().Message, ex);
        }
    }

    public void Dispose() => _stream.Dispose();
}

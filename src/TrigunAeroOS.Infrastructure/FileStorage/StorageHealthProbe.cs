using TrigunAeroOS.Application.Abstractions.Files;

namespace TrigunAeroOS.Infrastructure.FileStorage;

internal sealed class StorageHealthProbe(AppDataPaths paths) : IStorageHealthProbe
{
    public StorageHealth Read()
    {
        long? databaseBytes = null;
        long? free = null;
        long? total = null;
        try
        {
            var file = new FileInfo(paths.DatabaseFile);
            databaseBytes = file.Exists ? file.Length : null;
            var drive = new DriveInfo(Path.GetPathRoot(paths.Root)!);
            if (drive.IsReady)
            {
                free = drive.AvailableFreeSpace;
                total = drive.TotalSize;
            }
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ArgumentException)
        {
            // Diagnostics must never fail because a number could not be read; it shows as unknown.
        }

        return new StorageHealth(databaseBytes, free, total);
    }
}

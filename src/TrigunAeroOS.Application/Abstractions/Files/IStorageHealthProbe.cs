namespace TrigunAeroOS.Application.Abstractions.Files;

/// <summary>Disk facts for diagnostics. Sizes in bytes; null when they cannot be read.</summary>
public sealed record StorageHealth(long? DatabaseBytes, long? FreeBytesOnDataDrive, long? TotalBytesOnDataDrive);

public interface IStorageHealthProbe
{
    StorageHealth Read();
}

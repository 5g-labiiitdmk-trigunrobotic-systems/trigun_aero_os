using System.Security.Cryptography;
using TrigunAeroOS.Application.Abstractions.Gis;
using TrigunAeroOS.Infrastructure.FileStorage;

namespace TrigunAeroOS.Infrastructure.Gis;

/// <summary>
/// Copies imported map files into the managed Maps folder under a generated name (SEC-005,
/// GIS-005). The original file name is never used as a path. The copy is hashed again so the
/// stored file is exactly the one that was inspected.
/// </summary>
internal sealed class MapFileStore(AppDataPaths paths) : IMapFileStore
{
    public async Task<string> StoreAsync(string sourcePath, Guid layerId, string extension, string expectedSha256, CancellationToken cancellationToken)
    {
        if (extension is not (".geojson"))
        {
            throw new ArgumentException("Unsupported stored extension.", nameof(extension));
        }

        Directory.CreateDirectory(paths.Maps);
        var storedName = layerId.ToString("N") + extension;
        var target = Path.Combine(paths.Maps, storedName);

        await using (var source = new FileStream(sourcePath, FileMode.Open, FileAccess.Read, FileShare.Read, 81920, useAsync: true))
        await using (var destination = new FileStream(target, FileMode.CreateNew, FileAccess.Write, FileShare.None, 81920, useAsync: true))
        {
            await source.CopyToAsync(destination, cancellationToken).ConfigureAwait(false);
        }

        string actual;
        await using (var copy = new FileStream(target, FileMode.Open, FileAccess.Read, FileShare.Read, 81920, useAsync: true))
        {
            actual = Convert.ToHexStringLower(await SHA256.HashDataAsync(copy, cancellationToken).ConfigureAwait(false));
        }

        if (!string.Equals(actual, expectedSha256, StringComparison.Ordinal))
        {
            File.Delete(target);
            throw new IOException("The file changed while it was being imported. Try again.");
        }

        return storedName;
    }
}

using TrigunAeroOS.Domain.Maps;

namespace TrigunAeroOS.Application.Abstractions.Gis;

/// <summary>What an inspection found. <see cref="Errors"/> empty means the file can be imported.</summary>
public sealed record GisInspection(
    MapLayerFormat? Format,
    string? Crs,
    int FeatureCount,
    GeoBounds? Bounds,
    IReadOnlyList<string> GeometryTypes,
    long SizeBytes,
    string? Sha256,
    IReadOnlyList<string> Errors,
    IReadOnlyList<string> Warnings)
{
    public bool CanImport => Errors.Count == 0 && Format is not null && Sha256 is not null;
}

/// <summary>
/// Reads and checks a map file without trusting it (GIS-003, GIS-007, blueprint 11.2): type by
/// extension and content, size limit, spatial reference, and geometry validity. Never throws for
/// a bad file; problems come back as errors.
/// </summary>
public interface IGisFileInspector
{
    Task<GisInspection> InspectAsync(string filePath, CancellationToken cancellationToken);
}

/// <summary>Copies an accepted map file into the managed Maps folder (SEC-005).</summary>
public interface IMapFileStore
{
    /// <summary>Copies the file, checks the copy has the expected hash, and returns the stored file name.</summary>
    Task<string> StoreAsync(string sourcePath, Guid layerId, string extension, string expectedSha256, CancellationToken cancellationToken);
}

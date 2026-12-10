using TrigunAeroOS.Domain.Common;

namespace TrigunAeroOS.Domain.Maps;

public enum MapLayerFormat
{
    GeoJson,
}

/// <summary>West, south, east, north in EPSG:4326 degrees.</summary>
public readonly record struct GeoBounds(double West, double South, double East, double North);

/// <summary>
/// Metadata of an imported map layer (GIS-004, GIS-006). The file itself is copied into the
/// managed Maps folder so it stays available offline (GIS-005) and cannot change underneath.
/// </summary>
public sealed class MapLayer
{
    public const int MaxNameLength = 128;
    public const int MaxFileNameLength = 260;

    private MapLayer(Guid id, string name, MapLayerFormat format, string crs, string storedFileName, string originalFileName, long sizeBytes, string sha256, int featureCount, GeoBounds? bounds, string geometryTypes, Guid importedByUserId, DateTimeOffset importedAtUtc)
    {
        Id = id;
        Name = name;
        Format = format;
        Crs = crs;
        StoredFileName = storedFileName;
        OriginalFileName = originalFileName;
        SizeBytes = sizeBytes;
        Sha256 = sha256;
        FeatureCount = featureCount;
        Bounds = bounds;
        GeometryTypes = geometryTypes;
        ImportedByUserId = importedByUserId;
        ImportedAtUtc = importedAtUtc;
    }

    public Guid Id { get; }

    public string Name { get; }

    public MapLayerFormat Format { get; }

    /// <summary>Coordinate reference system shown to the user (GIS-006), for example "EPSG:4326".</summary>
    public string Crs { get; }

    /// <summary>File name inside the managed Maps folder.</summary>
    public string StoredFileName { get; }

    /// <summary>Name of the file as the user picked it. Shown only; never used as a path.</summary>
    public string OriginalFileName { get; }

    public long SizeBytes { get; }

    public string Sha256 { get; }

    public int FeatureCount { get; }

    public GeoBounds? Bounds { get; }

    /// <summary>Comma-separated geometry types found, for example "Point,Polygon".</summary>
    public string GeometryTypes { get; }

    public Guid ImportedByUserId { get; }

    public DateTimeOffset ImportedAtUtc { get; }

    public static MapLayer Create(Guid id, string name, MapLayerFormat format, string crs, string storedFileName, string originalFileName, long sizeBytes, string sha256, int featureCount, GeoBounds? bounds, string geometryTypes, Guid importedByUserId, DateTimeOffset importedAtUtc)
    {
        Guard.Defined(format, nameof(Format));
        if (sizeBytes < 0 || featureCount < 0)
        {
            throw new DomainValidationException("Size and feature count cannot be negative.");
        }

        if (sha256 is null || sha256.Length != 64)
        {
            throw new DomainValidationException("File hash must be a SHA-256 hex string.");
        }

        if (storedFileName is null || storedFileName.IndexOfAny(['/', '\\']) >= 0 || storedFileName.Contains("..", StringComparison.Ordinal))
        {
            throw new DomainValidationException("Stored file name must be a plain file name.");
        }

        return new MapLayer(
            Guard.NotEmpty(id, nameof(Id)),
            Guard.RequiredText(name, MaxNameLength, nameof(Name)),
            format,
            Guard.RequiredText(crs, 64, nameof(Crs)),
            Guard.RequiredText(storedFileName, MaxFileNameLength, nameof(StoredFileName)),
            Guard.RequiredText(originalFileName, MaxFileNameLength, nameof(OriginalFileName)),
            sizeBytes,
            sha256,
            featureCount,
            bounds,
            Guard.RequiredText(geometryTypes, 256, nameof(GeometryTypes)),
            Guard.NotEmpty(importedByUserId, nameof(ImportedByUserId)),
            Guard.Utc(importedAtUtc, nameof(ImportedAtUtc)));
    }
}

using System.Globalization;
using System.Security.Cryptography;
using System.Text.Json;
using Microsoft.Extensions.Options;
using NetTopologySuite.Features;
using NetTopologySuite.Geometries;
using NetTopologySuite.IO.Converters;
using NetTopologySuite.Operation.Valid;
using TrigunAeroOS.Application.Abstractions.Gis;
using TrigunAeroOS.Application.Settings;
using TrigunAeroOS.Domain.Maps;

namespace TrigunAeroOS.Infrastructure.Gis;

/// <summary>
/// Inspects map files without trusting them (GIS-003, GIS-007, blueprint 11.2). This build reads
/// GeoJSON (RFC 7946, WGS 84 longitude/latitude) with NetTopologySuite, which needs no native
/// code. GeoTIFF, Shapefile and GeoPackage are recognised by their content and refused with a
/// clear message until a GDAL build has passed its licence review (ADR-0006 item 5).
/// </summary>
internal sealed class GeoJsonFileInspector(IOptions<AppSettings> settings) : IGisFileInspector
{
    private const int MaxReportedErrors = 50;

    private static readonly HashSet<string> Wgs84Names = new(StringComparer.OrdinalIgnoreCase)
    {
        "urn:ogc:def:crs:OGC:1.3:CRS84",
        "urn:ogc:def:crs:OGC::CRS84",
        "EPSG:4326",
        "urn:ogc:def:crs:EPSG::4326",
    };

    private static readonly HashSet<string> GeometryTypeNames = new(StringComparer.Ordinal)
    {
        "Point", "MultiPoint", "LineString", "MultiLineString", "Polygon", "MultiPolygon", "GeometryCollection",
    };

    public async Task<GisInspection> InspectAsync(string filePath, CancellationToken cancellationToken)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(filePath);
        var gis = settings.Value.Gis ?? new GisSettings();
        var maxBytes = (long)gis.MaxImportMegabytes * 1024 * 1024;

        FileInfo info;
        try
        {
            info = new FileInfo(filePath);
            if (!info.Exists)
            {
                return Fail(0, "The file does not exist.");
            }
        }
        catch (Exception ex) when (ex is ArgumentException or NotSupportedException or IOException or UnauthorizedAccessException or System.Security.SecurityException)
        {
            return Fail(0, "The file path is not valid.");
        }

        if (info.Length == 0)
        {
            return Fail(0, "The file is empty.");
        }

        if (info.Length > maxBytes)
        {
            return Fail(info.Length, $"The file is larger than the {gis.MaxImportMegabytes} MB import limit.");
        }

        byte[] bytes;
        try
        {
            bytes = await File.ReadAllBytesAsync(filePath, cancellationToken).ConfigureAwait(false);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return Fail(info.Length, "The file could not be read.");
        }

        if (bytes.LongLength > maxBytes)
        {
            return Fail(bytes.LongLength, $"The file is larger than the {gis.MaxImportMegabytes} MB import limit.");
        }

        if (RecogniseOtherFormat(bytes) is { } other)
        {
            return Fail(bytes.LongLength, $"This looks like a {other} file. This build imports GeoJSON only; {other} support needs a GDAL build that has passed licence review.");
        }

        var extension = Path.GetExtension(filePath);
        if (!extension.Equals(".geojson", StringComparison.OrdinalIgnoreCase) && !extension.Equals(".json", StringComparison.OrdinalIgnoreCase))
        {
            return Fail(bytes.LongLength, "Unsupported file type. This build imports GeoJSON files (.geojson or .json).");
        }

        var sha256 = Convert.ToHexStringLower(SHA256.HashData(bytes));
        return Inspect(bytes, sha256, gis.MaxFeatures);
    }

    private static GisInspection Inspect(byte[] bytes, string sha256, int maxFeatures)
    {
        var errors = new List<string>();
        var warnings = new List<string>();
        var json = bytes.AsSpan();
        if (json.StartsWith((ReadOnlySpan<byte>)[0xEF, 0xBB, 0xBF]))
        {
            json = json[3..];
        }

        // Structure and CRS first, with a small depth limit, before any geometry is built.
        string type;
        try
        {
            using var document = JsonDocument.Parse(json.ToArray(), new JsonDocumentOptions { MaxDepth = 64 });
            var root = document.RootElement;
            if (root.ValueKind != JsonValueKind.Object || !root.TryGetProperty("type", out var typeElement) || typeElement.ValueKind != JsonValueKind.String)
            {
                return Fail(bytes.LongLength, "The file is JSON but not GeoJSON: it has no \"type\".", sha256);
            }

            type = typeElement.GetString()!;
            if (type != "FeatureCollection" && type != "Feature" && !GeometryTypeNames.Contains(type))
            {
                return Fail(bytes.LongLength, "The file's GeoJSON \"type\" is not one this build understands.", sha256);
            }

            if (root.TryGetProperty("crs", out var crs) && CrsProblem(crs, warnings) is { } crsProblem)
            {
                return Fail(bytes.LongLength, crsProblem, sha256);
            }
        }
        catch (JsonException ex)
        {
            return Fail(bytes.LongLength, string.Create(CultureInfo.InvariantCulture, $"The file is not valid JSON (line {(ex.LineNumber ?? 0) + 1})."), sha256);
        }

        List<Geometry?> geometries;
        try
        {
            var options = new JsonSerializerOptions { MaxDepth = 64 };
            options.Converters.Add(new GeoJsonConverterFactory());
            geometries = type switch
            {
                "FeatureCollection" => [.. (JsonSerializer.Deserialize<FeatureCollection>(json, options) ?? []).Select(f => f?.Geometry)],
                "Feature" => [JsonSerializer.Deserialize<IFeature>(json, options)?.Geometry],
                _ => [JsonSerializer.Deserialize<Geometry>(json, options)],
            };
        }
        catch (Exception ex) when (ex is JsonException or ArgumentException or InvalidOperationException or NotSupportedException or FormatException or IndexOutOfRangeException or NullReferenceException)
        {
            return Fail(bytes.LongLength, "The GeoJSON could not be read; its structure or coordinates are malformed.", sha256);
        }

        if (geometries.Count == 0)
        {
            return Fail(bytes.LongLength, "The file contains no features.", sha256);
        }

        if (geometries.Count > maxFeatures)
        {
            return Fail(bytes.LongLength, $"The file has more than {maxFeatures} features.", sha256);
        }

        var envelope = new Envelope();
        var types = new SortedSet<string>(StringComparer.Ordinal);
        var nullGeometries = 0;
        for (var i = 0; i < geometries.Count; i++)
        {
            var g = geometries[i];
            if (g is null || g.IsEmpty)
            {
                nullGeometries++;
                continue;
            }

            types.Add(g.GeometryType);
            if (CoordinateProblem(g) is { } coordinateProblem)
            {
                AddError(errors, $"Feature {i}: {coordinateProblem}");
                continue;
            }

            try
            {
                var validity = new IsValidOp(g).ValidationError;
                if (validity is not null)
                {
                    AddError(errors, $"Feature {i}: invalid {g.GeometryType} ({validity.Message}).");
                    continue;
                }
            }
            catch (Exception ex) when (ex is TopologyException or ArgumentException or InvalidOperationException)
            {
                AddError(errors, $"Feature {i}: the geometry could not be checked.");
                continue;
            }

            envelope.ExpandToInclude(g.EnvelopeInternal);
        }

        if (nullGeometries > 0)
        {
            warnings.Add($"{nullGeometries} feature(s) have no geometry and will not be drawn.");
        }

        if (types.Count == 0)
        {
            AddError(errors, "No feature has a usable geometry.");
        }

        GeoBounds? bounds = envelope.IsNull ? null : new GeoBounds(envelope.MinX, envelope.MinY, envelope.MaxX, envelope.MaxY);
        return new GisInspection(MapLayerFormat.GeoJson, "EPSG:4326", geometries.Count, bounds, [.. types], bytes.LongLength, sha256, errors, warnings);
    }

    /// <summary>RFC 7946 GeoJSON is always WGS 84 longitude/latitude; an older "crs" member is accepted only when it says so.</summary>
    private static string? CrsProblem(JsonElement crs, List<string> warnings)
    {
        if (crs.ValueKind == JsonValueKind.Null)
        {
            return null;
        }

        var name = crs.ValueKind == JsonValueKind.Object
            && crs.TryGetProperty("properties", out var props) && props.ValueKind == JsonValueKind.Object
            && props.TryGetProperty("name", out var n) && n.ValueKind == JsonValueKind.String
                ? n.GetString()
                : null;
        if (name is null || !Wgs84Names.Contains(name))
        {
            return "Unsupported coordinate reference system. This build reads GeoJSON in WGS 84 longitude/latitude (RFC 7946) only; reproject the file first.";
        }

        if (name.Contains("EPSG", StringComparison.OrdinalIgnoreCase))
        {
            warnings.Add("The file declares EPSG:4326; coordinates are read in GeoJSON order (longitude, latitude).");
        }

        return null;
    }

    private static string? CoordinateProblem(Geometry g)
    {
        foreach (var c in g.Coordinates)
        {
            if (!double.IsFinite(c.X) || !double.IsFinite(c.Y))
            {
                return "a coordinate is not a number.";
            }

            if (c.X is < -180 or > 180 || c.Y is < -90 or > 90)
            {
                return "a coordinate is outside longitude -180..180 / latitude -90..90. The file may be in a projected CRS.";
            }
        }

        return null;
    }

    private static void AddError(List<string> errors, string message)
    {
        if (errors.Count < MaxReportedErrors)
        {
            errors.Add(message);
        }
        else if (errors.Count == MaxReportedErrors)
        {
            errors.Add("More problems were found; only the first ones are listed.");
        }
    }

    /// <summary>Identifies other GIS formats by their first bytes, so a renamed file is still recognised.</summary>
    private static string? RecogniseOtherFormat(byte[] bytes)
    {
        var head = bytes.AsSpan(0, Math.Min(bytes.Length, 16));
        if (head.StartsWith("II*\0"u8) || head.StartsWith("MM\0*"u8) || head.StartsWith("II+\0"u8) || head.StartsWith("MM\0+"u8))
        {
            return "GeoTIFF/TIFF";
        }

        if (head.StartsWith((ReadOnlySpan<byte>)[0x00, 0x00, 0x27, 0x0A]))
        {
            return "Shapefile";
        }

        if (head.StartsWith("SQLite format 3\0"u8))
        {
            return "GeoPackage/SQLite";
        }

        if (head.StartsWith("PK\x03\x04"u8))
        {
            return "zip archive (for example a zipped Shapefile or KMZ)";
        }

        return null;
    }

    private static GisInspection Fail(long size, string error, string? sha256 = null) =>
        new(null, null, 0, null, [], size, sha256, [error], []);
}

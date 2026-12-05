using Microsoft.Extensions.Options;
using TrigunAeroOS.Application.Abstractions.Persistence;
using TrigunAeroOS.Application.Maps;
using TrigunAeroOS.Application.Security;
using TrigunAeroOS.Application.Settings;
using TrigunAeroOS.Domain.Security;
using TrigunAeroOS.Domain.Users;
using TrigunAeroOS.Infrastructure.Gis;
using TrigunAeroOS.Infrastructure.Tests.Security;

namespace TrigunAeroOS.Infrastructure.Tests.Gis;

/// <summary>Blueprint 13.3 "GIS": supported import, invalid geometry, unsupported CRS, corrupt and oversized files.</summary>
public sealed class MapLayerImportTests : IAsyncLifetime
{
    private const string Square = """
        {"type":"FeatureCollection","features":[
          {"type":"Feature","properties":{"name":"field"},"geometry":{"type":"Polygon","coordinates":[[[20,10],[20.01,10],[20.01,10.01],[20,10.01],[20,10]]]}},
          {"type":"Feature","properties":{},"geometry":{"type":"Point","coordinates":[20.005,10.005]}}
        ]}
        """;

    private static readonly CancellationToken Ct = CancellationToken.None;

    private SecurityHarness _h = null!;
    private string _inbox = null!;

    public async Task InitializeAsync()
    {
        _h = await SecurityHarness.CreateAsync();
        await _h.SignInAdminAsync();
        _inbox = Directory.CreateTempSubdirectory("trigun-gis-").FullName;
    }

    public async Task DisposeAsync()
    {
        Directory.Delete(_inbox, recursive: true);
        await _h.DisposeAsync();
    }

    private MapLayerService Service(Desk desk, AppSettings? settings = null) =>
        new(_h.Db.UnitOfWork, desk.Authorization, new GeoJsonFileInspector(Options.Create(settings ?? new AppSettings())), new MapFileStore(_h.Db.Paths), _h.Clock);

    private string Write(string name, string text) => WriteBytes(name, System.Text.Encoding.UTF8.GetBytes(text));

    private string WriteBytes(string name, byte[] bytes)
    {
        var path = Path.Combine(_inbox, name);
        File.WriteAllBytes(path, bytes);
        return path;
    }

    [Fact]
    public async Task Valid_geojson_is_imported_copied_and_listed()
    {
        var service = Service(_h.Desk);
        var source = Write("fields.geojson", Square);

        var result = await service.ImportAsync(source, "Survey fields", Ct);

        Assert.True(result.Succeeded, string.Join("; ", result.Inspection.Errors));
        var layer = result.Layer!;
        Assert.Equal(2, layer.FeatureCount);
        Assert.Equal(20, layer.Bounds!.Value.West, 9);
        Assert.Equal(10.01, layer.Bounds.Value.North, 9);
        Assert.Equal("fields.geojson", layer.OriginalFileName);

        var stored = Path.Combine(_h.Db.Paths.Maps, layer.StoredFileName);
        Assert.True(File.Exists(stored));
        Assert.Equal(await File.ReadAllBytesAsync(source), await File.ReadAllBytesAsync(stored));
        Assert.DoesNotContain("fields", layer.StoredFileName, StringComparison.Ordinal);

        var listed = Assert.Single(await service.ListAsync(new PageRequest(0, 10), Ct));
        Assert.Equal(layer.Id, listed.Id);
        Assert.Equal(layer.Sha256, listed.Sha256);
    }

    public static TheoryData<string, string, string> BadGeoJson => new()
    {
        { "bowtie.geojson", """{"type":"Polygon","coordinates":[[[0,0],[1,1],[1,0],[0,1],[0,0]]]}""", "invalid Polygon" },
        { "projected.geojson", """{"type":"FeatureCollection","crs":{"type":"name","properties":{"name":"urn:ogc:def:crs:EPSG::32643"}},"features":[]}""", "coordinate reference system" },
        { "metres.geojson", """{"type":"Point","coordinates":[512000,1105000]}""", "outside longitude" },
        { "broken.geojson", """{"type":"FeatureCollection","features":[""", "not valid JSON" },
        { "notgeo.json", """{"hello":"world"}""", "not GeoJSON" },
        { "empty.geojson", """{"type":"FeatureCollection","features":[]}""", "no features" },
        { "shortring.geojson", """{"type":"Polygon","coordinates":[[[0,0],[1,1]]]}""", "could not be read" },
        { "fields.kml", Square, "Unsupported file type" },
    };

    [Theory]
    [MemberData(nameof(BadGeoJson))]
    public async Task Bad_files_are_refused_with_a_reason_and_nothing_is_stored(string name, string content, string reason)
    {
        var service = Service(_h.Desk);
        var result = await service.ImportAsync(Write(name, content), "Layer", Ct);

        Assert.False(result.Succeeded);
        Assert.Contains(result.Inspection.Errors, e => e.Contains(reason, StringComparison.OrdinalIgnoreCase));
        Assert.Empty(await service.ListAsync(new PageRequest(0, 10), Ct));
        Assert.Empty(Directory.EnumerateFiles(_h.Db.Paths.Maps));
        var refusals = (long)(await _h.Db.ScalarAsync("SELECT COUNT(*) FROM audit_events WHERE event_type = 'map_layer.rejected';"))!;
        Assert.Equal(1, refusals);
    }

    [Theory]
    [InlineData("terrain.tif", new byte[] { 0x49, 0x49, 0x2A, 0x00, 0x08, 0x00 }, "GeoTIFF")]
    [InlineData("roads.shp", new byte[] { 0x00, 0x00, 0x27, 0x0A, 0x00, 0x00 }, "Shapefile")]
    [InlineData("parcels.gpkg", new byte[] { 0x53, 0x51, 0x4C, 0x69, 0x74, 0x65, 0x20, 0x66, 0x6F, 0x72, 0x6D, 0x61, 0x74, 0x20, 0x33, 0x00 }, "GeoPackage")]
    public async Task Other_gis_formats_are_recognised_and_refused_until_gdal_is_approved(string name, byte[] header, string format)
    {
        var bytes = header.Concat(new byte[200]).ToArray();
        var inspection = await Service(_h.Desk).InspectAsync(WriteBytes(name, bytes), Ct);

        Assert.False(inspection.CanImport);
        Assert.Contains(inspection.Errors, e => e.Contains(format, StringComparison.Ordinal));
    }

    [Fact]
    public async Task Files_over_the_size_limit_are_refused_before_parsing()
    {
        var settings = new AppSettings();
        settings.Gis.MaxImportMegabytes = 1;
        var big = Write("big.geojson", "{\"type\":\"Point\",\"coordinates\":[1,1]}" + new string(' ', 1024 * 1024 + 10));

        var inspection = await Service(_h.Desk, settings).InspectAsync(big, Ct);

        Assert.False(inspection.CanImport);
        Assert.Contains(inspection.Errors, e => e.Contains("1 MB", StringComparison.Ordinal));
        Assert.Null(inspection.Sha256);
    }

    [Fact]
    public async Task Missing_file_is_reported_not_thrown()
    {
        var inspection = await Service(_h.Desk).InspectAsync(Path.Combine(_inbox, "nope.geojson"), Ct);
        Assert.False(inspection.CanImport);
    }

    [Fact]
    public async Task Feature_without_geometry_is_a_warning_not_an_error()
    {
        var json = """{"type":"FeatureCollection","features":[{"type":"Feature","properties":{},"geometry":null},{"type":"Feature","properties":{},"geometry":{"type":"Point","coordinates":[1,1]}}]}""";
        var inspection = await Service(_h.Desk).InspectAsync(Write("partial.geojson", json), Ct);

        Assert.True(inspection.CanImport, string.Join("; ", inspection.Errors));
        Assert.Single(inspection.Warnings);
    }

    [Fact]
    public async Task Only_planners_and_admins_can_import_but_everyone_can_view()
    {
        var (_, viewer) = await _h.CreateReadyUserAsync("viewer1", UserRole.Viewer, "viewer passphrase 1");
        var (_, planner) = await _h.CreateReadyUserAsync("planner1", UserRole.Planner, "planner passphrase 1");
        var source = Write("fields.geojson", Square);

        var denied = await Assert.ThrowsAsync<AuthorizationDeniedException>(() => Service(viewer).ImportAsync(source, "Layer", Ct));
        Assert.Equal(Permission.ManageMapLayers, denied.Permission);
        Assert.True((await Service(planner).ImportAsync(source, "Layer", Ct)).Succeeded);
        Assert.Single(await Service(viewer).ListAsync(new PageRequest(0, 10), Ct));
    }
}

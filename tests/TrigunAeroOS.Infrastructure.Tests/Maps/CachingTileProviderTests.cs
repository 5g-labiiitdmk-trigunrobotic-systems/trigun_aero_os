using System.Net;
using System.Net.Http.Headers;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using Microsoft.Extensions.Time.Testing;
using TrigunAeroOS.Application.Abstractions.Maps;
using TrigunAeroOS.Application.Maps;
using TrigunAeroOS.Application.Settings;
using TrigunAeroOS.Infrastructure.FileStorage;
using TrigunAeroOS.Infrastructure.Maps;

namespace TrigunAeroOS.Infrastructure.Tests.Maps;

/// <summary>
/// ADR-0018: the street-map tile cache, and the OpenStreetMap tile usage policy it follows
/// (identifying User-Agent, at most two downloads at a time, reuse while fresh, revalidation,
/// back off when refused or offline). No real tile server is contacted.
/// </summary>
public sealed class CachingTileProviderTests : IDisposable
{
    private static readonly byte[] Png = [0x89, (byte)'P', (byte)'N', (byte)'G', 0x0D, 0x0A, 0x1A, 0x0A, 1, 2, 3, 4];
    private static readonly TileId Tile = new(15, 19_660, 15_473);
    private static readonly CancellationToken Ct = CancellationToken.None;

    private readonly string _root = Directory.CreateTempSubdirectory("trigun-tiles-").FullName;
    private readonly FakeTimeProvider _time = new(new DateTimeOffset(2026, 12, 17, 8, 0, 0, TimeSpan.Zero));

    [Fact]
    public async Task A_downloaded_tile_is_cached_on_disk_and_reused_while_fresh()
    {
        var server = new FakeServer(_ => Ok(TimeSpan.FromDays(3), "\"v1\""));
        using var tiles = Create(server);

        Assert.Equal(Png, await tiles.GetAsync(Tile, Ct));
        Assert.Equal(Png, await tiles.GetAsync(Tile, Ct));
        Assert.Equal(1, server.Requests);
        Assert.Equal(Png, tiles.TryGetCached(Tile));
        Assert.Equal("https://tile.openstreetmap.org/15/19660/15473.png", server.LastUri);
        Assert.True(File.Exists(Path.Combine(tiles.CacheDirectory, "15", "19660", "15473.tile")));
        Assert.Contains("tile.openstreetmap.org", tiles.CacheDirectory, StringComparison.Ordinal);
    }

    [Fact]
    public async Task An_expired_tile_is_revalidated_and_a_304_keeps_the_cached_copy()
    {
        var server = new FakeServer(r => r.Headers.IfNoneMatch.Count > 0 ? NotModified(TimeSpan.FromDays(2)) : Ok(TimeSpan.FromDays(1), "\"v1\""));
        using var tiles = Create(server);

        await tiles.GetAsync(Tile, Ct);
        _time.Advance(TimeSpan.FromDays(1.5));
        Assert.Equal(Png, await tiles.GetAsync(Tile, Ct));
        Assert.Equal(2, server.Requests);
        Assert.Equal("\"v1\"", server.LastIfNoneMatch);

        // The 304 renewed the cache time: no request for the next two days.
        _time.Advance(TimeSpan.FromDays(1));
        await tiles.GetAsync(Tile, Ct);
        Assert.Equal(2, server.Requests);
    }

    [Fact]
    public async Task Offline_the_cached_tile_is_still_shown_and_requests_pause()
    {
        var online = true;
        var server = new FakeServer(_ => online ? Ok(TimeSpan.FromHours(1), null) : throw new HttpRequestException("No route to host"));
        using var tiles = Create(server);
        await tiles.GetAsync(Tile, Ct);

        online = false;
        _time.Advance(TimeSpan.FromHours(2));
        Assert.Equal(Png, await tiles.GetAsync(Tile, Ct)); // stale copy, network failed
        Assert.Null(await tiles.GetAsync(Tile with { X = 1 }, Ct)); // never seen, nothing to show
        Assert.Equal(2, server.Requests); // the second tile was not even tried: paused after the failure

        _time.Advance(TimeSpan.FromMinutes(1));
        online = true;
        Assert.Equal(Png, await tiles.GetAsync(Tile with { X = 1 }, Ct));
    }

    [Theory]
    [InlineData(HttpStatusCode.TooManyRequests)]
    [InlineData(HttpStatusCode.Forbidden)]
    public async Task When_the_server_refuses_downloads_stop_for_five_minutes(HttpStatusCode status)
    {
        var server = new FakeServer(_ => new HttpResponseMessage(status));
        using var tiles = Create(server);

        Assert.Null(await tiles.GetAsync(Tile, Ct));
        Assert.Null(await tiles.GetAsync(Tile with { X = 2 }, Ct));
        Assert.Equal(1, server.Requests);
        _time.Advance(TimeSpan.FromMinutes(6));
        await tiles.GetAsync(Tile with { X = 3 }, Ct);
        Assert.Equal(2, server.Requests);
    }

    [Fact]
    public async Task Requests_identify_the_app_and_never_exceed_two_at_a_time()
    {
        var server = new FakeServer(_ => Ok(TimeSpan.FromDays(7), null), delay: TimeSpan.FromMilliseconds(80));
        using var tiles = Create(server, s => s.Contact = "ops@example.org");

        await Task.WhenAll(Enumerable.Range(0, 10).Select(i => tiles.GetAsync(Tile with { X = i }, Ct)));

        Assert.Equal(10, server.Requests);
        Assert.True(server.MostAtOnce <= 2, $"{server.MostAtOnce} downloads at once");
        Assert.StartsWith("TrigunAeroOS/", server.LastUserAgent, StringComparison.Ordinal);
        Assert.Contains("ops@example.org", server.LastUserAgent, StringComparison.Ordinal);
    }

    [Fact]
    public async Task The_same_tile_asked_for_twice_at_once_is_downloaded_once()
    {
        var server = new FakeServer(_ => Ok(TimeSpan.FromDays(7), null), delay: TimeSpan.FromMilliseconds(100));
        using var tiles = Create(server);

        await Task.WhenAll(tiles.GetAsync(Tile, Ct), tiles.GetAsync(Tile, Ct), tiles.GetAsync(Tile, Ct));

        Assert.Equal(1, server.Requests);
    }

    [Fact]
    public async Task Disabled_invalid_too_deep_or_non_image_tiles_are_never_fetched_or_kept()
    {
        var server = new FakeServer(_ => new HttpResponseMessage(HttpStatusCode.OK) { Content = new StringContent("<html>blocked</html>") });
        using (var off = Create(server, s => s.Enabled = false))
        {
            Assert.Null(await off.GetAsync(Tile, Ct));
        }

        using var tiles = Create(server);
        Assert.Null(await tiles.GetAsync(new TileId(20, 1, 1), Ct)); // beyond MaxZoom 19
        Assert.Null(await tiles.GetAsync(new TileId(2, 4, 0), Ct)); // no such column
        Assert.Equal(0, server.Requests);

        Assert.Null(await tiles.GetAsync(Tile, Ct)); // an HTML page is not a tile
        Assert.Null(tiles.TryGetCached(Tile));
    }

    [Fact]
    public async Task The_cache_is_trimmed_to_its_size_limit_oldest_first()
    {
        var big = new byte[400 * 1024];
        Png.CopyTo(big, 0);
        var server = new FakeServer(_ => new HttpResponseMessage(HttpStatusCode.OK) { Content = new ByteArrayContent(big) });
        using var tiles = Create(server, s => s.MaxCacheMegabytes = 10);
        for (var i = 0; i < 40; i++)
        {
            await tiles.GetAsync(Tile with { X = i }, Ct);
            File.SetLastWriteTimeUtc(Path.Combine(tiles.CacheDirectory, "15", i.ToString(System.Globalization.CultureInfo.InvariantCulture), "15473.tile"), new DateTime(2026, 1, 1).AddMinutes(i));
        }

        tiles.TrimCache();

        var left = Directory.EnumerateFiles(tiles.CacheDirectory, "*.tile", SearchOption.AllDirectories).Sum(f => new FileInfo(f).Length);
        Assert.True(left <= 9 * 1024 * 1024, $"{left} bytes left");
        Assert.Null(tiles.TryGetCached(Tile with { X = 0 })); // oldest gone
        Assert.NotNull(tiles.TryGetCached(Tile with { X = 39 })); // newest kept
    }

    [Fact]
    public void Web_mercator_maths_is_consistent()
    {
        // Zoom 1 is four tiles meeting at 0°, 0°; the top edge is the projection's latitude limit.
        Assert.Equal(1, WebMercator.TileX(0, 1), 9);
        Assert.Equal(1, WebMercator.TileY(0, 1), 9);
        Assert.Equal(0, WebMercator.TileX(-180, 7), 9);
        Assert.Equal(0, WebMercator.TileY(WebMercator.MaxLatitude, 7), 6);
        Assert.Equal(128, WebMercator.TileY(-WebMercator.MaxLatitude, 7), 6);
        Assert.Equal(-180, WebMercator.Longitude(0, 3), 9);
        Assert.Equal(WebMercator.MaxLatitude, WebMercator.Latitude(0, 0), 6);
        Assert.Equal(0, WebMercator.Latitude(4, 3), 9);
        Assert.Equal(52.516, WebMercator.Latitude(WebMercator.TileY(52.516, 12), 12), 9);
        Assert.Equal(156_543.03, WebMercator.MetersPerPixel(0, 0), 1);

        // 1 m per screen pixel at the equator: zoom 17 (1.19 m) is not fine enough, 18 (0.60 m) is.
        Assert.Equal(18, WebMercator.ZoomFor(1.0, 0, 19));
        Assert.Equal(19, WebMercator.ZoomFor(0.01, 0, 19));
        Assert.Equal(0, WebMercator.ZoomFor(1e9, 0, 19));
    }

    public void Dispose()
    {
        try
        {
            Directory.Delete(_root, recursive: true);
        }
        catch (IOException)
        {
        }
    }

    private static HttpResponseMessage Ok(TimeSpan maxAge, string? etag)
    {
        var response = new HttpResponseMessage(HttpStatusCode.OK) { Content = new ByteArrayContent(Png) };
        response.Content.Headers.ContentType = new MediaTypeHeaderValue("image/png");
        response.Headers.CacheControl = new CacheControlHeaderValue { MaxAge = maxAge };
        if (etag is not null)
        {
            response.Headers.ETag = EntityTagHeaderValue.Parse(etag);
        }

        return response;
    }

    private static HttpResponseMessage NotModified(TimeSpan maxAge)
    {
        var response = new HttpResponseMessage(HttpStatusCode.NotModified);
        response.Headers.CacheControl = new CacheControlHeaderValue { MaxAge = maxAge };
        return response;
    }

    private CachingTileProvider Create(FakeServer server, Action<MapTileSettings>? change = null)
    {
        var settings = new AppSettings();
        change?.Invoke(settings.MapTiles);
        var paths = new AppDataPaths(_root, "Data/test.db");
        return new CachingTileProvider(paths, Options.Create(settings), _time, NullLogger<CachingTileProvider>.Instance, server);
    }

    private sealed class FakeServer(Func<HttpRequestMessage, HttpResponseMessage> answer, TimeSpan delay = default) : HttpMessageHandler
    {
        private int _now;
        private int _requests;
        private int _most;

        public int Requests => _requests;

        public int MostAtOnce => _most;

        public string? LastUri { get; private set; }

        public string? LastUserAgent { get; private set; }

        public string? LastIfNoneMatch { get; private set; }

        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            Interlocked.Increment(ref _requests);
            var now = Interlocked.Increment(ref _now);
            int most;
            while (now > (most = _most) && Interlocked.CompareExchange(ref _most, now, most) != most)
            {
            }

            try
            {
                LastUri = request.RequestUri?.ToString();
                LastUserAgent = request.Headers.UserAgent.ToString();
                LastIfNoneMatch = request.Headers.IfNoneMatch.FirstOrDefault()?.ToString();
                if (delay > TimeSpan.Zero)
                {
                    await Task.Delay(delay, cancellationToken);
                }

                return answer(request);
            }
            finally
            {
                Interlocked.Decrement(ref _now);
            }
        }
    }
}

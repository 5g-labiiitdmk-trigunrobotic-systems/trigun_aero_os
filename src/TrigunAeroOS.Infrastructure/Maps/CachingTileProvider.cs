using System.Collections.Concurrent;
using System.Globalization;
using System.Net;
using System.Net.Http.Headers;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using TrigunAeroOS.Application.Abstractions.Maps;
using TrigunAeroOS.Application.Settings;
using TrigunAeroOS.Infrastructure.FileStorage;

namespace TrigunAeroOS.Infrastructure.Maps;

/// <summary>
/// Street-map tiles with a disk cache (ADR-0018). Follows the OpenStreetMap tile usage policy:
/// an identifying User-Agent, at most <see cref="MapTileSettings.MaxConcurrentDownloads"/>
/// downloads at once, a cached tile is reused until the server's cache time runs out and is then
/// revalidated (If-None-Match / If-Modified-Since), only tiles the user looks at are fetched
/// (nothing is pre-downloaded), and requests stop for a while after a failure or a "too many
/// requests" answer. When the network is not there, cached tiles are used even if out of date,
/// so areas viewed before keep working in the field.
/// </summary>
internal sealed partial class CachingTileProvider : IMapTileProvider, IDisposable
{
    private const int MaxTileBytes = 2 * 1024 * 1024;
    private const int TrimEveryWrites = 100;
    private static readonly TimeSpan OfflinePause = TimeSpan.FromSeconds(30);
    private static readonly TimeSpan RefusedPause = TimeSpan.FromMinutes(5);

    private readonly MapTileSettings _settings;
    private readonly TimeProvider _time;
    private readonly ILogger<CachingTileProvider> _logger;
    private readonly HttpClient _client;
    private readonly SemaphoreSlim _downloads;
    private readonly ConcurrentDictionary<TileId, Task<byte[]?>> _inFlight = new();
    private readonly Lock _pauseLock = new();
    private DateTimeOffset _pausedUntil = DateTimeOffset.MinValue;
    private int _writes;

    public CachingTileProvider(AppDataPaths paths, IOptions<AppSettings> options, TimeProvider time, ILogger<CachingTileProvider> logger)
        : this(paths, options, time, logger, new SocketsHttpHandler
        {
            AutomaticDecompression = DecompressionMethods.All,
            ConnectTimeout = TimeSpan.FromSeconds(10),
            PooledConnectionLifetime = TimeSpan.FromMinutes(5),
        })
    {
    }

    internal CachingTileProvider(AppDataPaths paths, IOptions<AppSettings> options, TimeProvider time, ILogger<CachingTileProvider> logger, HttpMessageHandler handler)
    {
        ArgumentNullException.ThrowIfNull(paths);
        ArgumentNullException.ThrowIfNull(options);
        _settings = options.Value.MapTiles ?? new MapTileSettings();
        _time = time;
        _logger = logger;
        _client = new HttpClient(handler) { Timeout = TimeSpan.FromSeconds(20) };
        _client.DefaultRequestHeaders.UserAgent.ParseAdd(UserAgent(_settings.Contact));
        _downloads = new SemaphoreSlim(Math.Clamp(_settings.MaxConcurrentDownloads, 1, 4));
        CacheDirectory = Path.Combine(paths.Maps, "TileCache", HostKey(_settings.UrlTemplate));
    }

    public bool IsEnabled => _settings.Enabled;

    public int MaxZoom => _settings.MaxZoom;

    public string Attribution => _settings.Attribution;

    public string AttributionUrl => _settings.AttributionUrl;

    /// <summary>Where this server's tiles are kept: Maps\TileCache\&lt;server&gt;\z\x\y.tile.</summary>
    internal string CacheDirectory { get; }

    /// <summary>The User-Agent sent with every tile request.</summary>
    internal string UserAgentHeader => _client.DefaultRequestHeaders.UserAgent.ToString();

    public byte[]? TryGetCached(TileId tile)
    {
        if (!Usable(tile))
        {
            return null;
        }

        try
        {
            var file = TileFile(tile);
            return File.Exists(file) ? File.ReadAllBytes(file) : null;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return null;
        }
    }

    public async Task<byte[]?> GetAsync(TileId tile, CancellationToken cancellationToken)
    {
        if (!IsEnabled || !Usable(tile))
        {
            return null;
        }

        var cached = TryGetCached(tile);
        var meta = cached is null ? null : ReadMeta(tile);
        if (cached is not null && meta is not null && meta.Value.ExpiresUtc > _time.GetUtcNow())
        {
            return cached;
        }

        // One download per tile, however many screens ask for it.
        var task = _inFlight.GetOrAdd(tile, t => DownloadAsync(t, cached, meta, cancellationToken));
        try
        {
            return await task.ConfigureAwait(false);
        }
        finally
        {
            _inFlight.TryRemove(new KeyValuePair<TileId, Task<byte[]?>>(tile, task));
        }
    }

    public void Dispose()
    {
        _client.Dispose();
        _downloads.Dispose();
    }

    internal static string UserAgent(string? contact)
    {
        var version = typeof(CachingTileProvider).Assembly.GetName().Version;
        var product = version is null ? "TrigunAeroOS" : $"TrigunAeroOS/{version.Major}.{version.Minor}.{Math.Max(0, version.Build)}";
        var comment = string.IsNullOrWhiteSpace(contact) ? "desktop ground control station" : "desktop ground control station; " + Sanitise(contact);
        return product + " (" + comment + ")";
    }

    private static string Sanitise(string text) =>
        new([.. text.Trim().Where(c => c is >= ' ' and <= '~' and not '(' and not ')')]);

    private static string HostKey(string template)
    {
        var sample = template.Replace("{z}", "0", StringComparison.Ordinal).Replace("{x}", "0", StringComparison.Ordinal).Replace("{y}", "0", StringComparison.Ordinal);
        var host = Uri.TryCreate(sample, UriKind.Absolute, out var uri) ? uri.Host : "tiles";
        return new string([.. host.Select(c => char.IsAsciiLetterOrDigit(c) || c is '.' or '-' ? c : '_')]);
    }

    private static bool LooksLikeImage(byte[] bytes) =>
        bytes.Length > 8
        && ((bytes[0] == 0x89 && bytes[1] == (byte)'P' && bytes[2] == (byte)'N' && bytes[3] == (byte)'G')
            || (bytes[0] == 0xFF && bytes[1] == 0xD8)
            || (bytes[0] == (byte)'R' && bytes[1] == (byte)'I' && bytes[2] == (byte)'F' && bytes[3] == (byte)'F'));

    private bool Usable(TileId tile) => tile.IsValid && tile.Zoom <= _settings.MaxZoom;

    private string TileFile(TileId tile) =>
        Path.Combine(CacheDirectory, tile.Zoom.ToString(CultureInfo.InvariantCulture), tile.X.ToString(CultureInfo.InvariantCulture), tile.Y.ToString(CultureInfo.InvariantCulture) + ".tile");

    private Uri TileUri(TileId tile) => new(_settings.UrlTemplate
        .Replace("{z}", tile.Zoom.ToString(CultureInfo.InvariantCulture), StringComparison.Ordinal)
        .Replace("{x}", tile.X.ToString(CultureInfo.InvariantCulture), StringComparison.Ordinal)
        .Replace("{y}", tile.Y.ToString(CultureInfo.InvariantCulture), StringComparison.Ordinal));

    private async Task<byte[]?> DownloadAsync(TileId tile, byte[]? cached, TileMeta? meta, CancellationToken cancellationToken)
    {
        if (IsPaused())
        {
            return cached;
        }

        await _downloads.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            if (IsPaused())
            {
                return cached;
            }

            using var request = new HttpRequestMessage(HttpMethod.Get, TileUri(tile));
            if (cached is not null && meta is { } m)
            {
                if (!string.IsNullOrEmpty(m.ETag) && EntityTagHeaderValue.TryParse(m.ETag, out var etag))
                {
                    request.Headers.IfNoneMatch.Add(etag);
                }

                if (m.LastModifiedUtc is { } lastModified)
                {
                    request.Headers.IfModifiedSince = lastModified;
                }
            }

            using var response = await _client.SendAsync(request, HttpCompletionOption.ResponseHeadersRead, cancellationToken).ConfigureAwait(false);
            if (response.StatusCode == HttpStatusCode.NotModified && cached is not null)
            {
                WriteMeta(tile, Expiry(response), meta?.ETag, meta?.LastModifiedUtc);
                return cached;
            }

            if (response.StatusCode is HttpStatusCode.TooManyRequests or HttpStatusCode.Forbidden or HttpStatusCode.ServiceUnavailable)
            {
                // The server is asking us to back off (or has blocked this client): stop for a while.
                Pause(RefusedPause);
                LogRefused(_logger, (int)response.StatusCode);
                return cached;
            }

            if (!response.IsSuccessStatusCode)
            {
                if (response.StatusCode != HttpStatusCode.NotFound)
                {
                    Pause(OfflinePause);
                }

                return cached;
            }

            if (response.Content.Headers.ContentLength is > MaxTileBytes)
            {
                return cached;
            }

            var bytes = await response.Content.ReadAsByteArrayAsync(cancellationToken).ConfigureAwait(false);
            if (bytes.Length > MaxTileBytes || !LooksLikeImage(bytes))
            {
                return cached;
            }

            Save(tile, bytes, Expiry(response), response.Headers.ETag?.ToString(), response.Content.Headers.LastModified);
            return bytes;
        }
        catch (Exception ex) when (ex is HttpRequestException || (ex is TaskCanceledException && !cancellationToken.IsCancellationRequested))
        {
            // Offline, DNS failure, firewall or timeout: use what is cached and try again later.
            Pause(OfflinePause);
            LogUnreachable(_logger, ex is HttpRequestException ? "no connection" : "timed out");
            return cached;
        }
        finally
        {
            _downloads.Release();
        }
    }

    private DateTimeOffset Expiry(HttpResponseMessage response)
    {
        var now = _time.GetUtcNow();
        if (response.Headers.CacheControl?.MaxAge is { } maxAge)
        {
            return now + maxAge;
        }

        if (response.Content.Headers.Expires is { } expires)
        {
            return expires;
        }

        return now + TimeSpan.FromDays(Math.Max(1, _settings.DefaultCacheDays));
    }

    private void Save(TileId tile, byte[] bytes, DateTimeOffset expires, string? etag, DateTimeOffset? lastModified)
    {
        try
        {
            var file = TileFile(tile);
            Directory.CreateDirectory(Path.GetDirectoryName(file)!);
            var temp = file + ".tmp";
            File.WriteAllBytes(temp, bytes);
            File.Move(temp, file, overwrite: true);
            WriteMeta(tile, expires, etag, lastModified);
            if (Interlocked.Increment(ref _writes) % TrimEveryWrites == 0)
            {
                _ = Task.Run(TrimCache);
            }
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            // A full or read-only disk only costs the cache; the tile is still shown.
            LogCacheWriteFailed(_logger, ex);
        }
    }

    private void WriteMeta(TileId tile, DateTimeOffset expires, string? etag, DateTimeOffset? lastModified)
    {
        try
        {
            var lines = string.Join('\n',
                expires.ToUnixTimeMilliseconds().ToString(CultureInfo.InvariantCulture),
                etag ?? string.Empty,
                lastModified?.ToUnixTimeMilliseconds().ToString(CultureInfo.InvariantCulture) ?? string.Empty);
            File.WriteAllText(Path.ChangeExtension(TileFile(tile), ".meta"), lines);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            LogCacheWriteFailed(_logger, ex);
        }
    }

    private TileMeta? ReadMeta(TileId tile)
    {
        try
        {
            var file = Path.ChangeExtension(TileFile(tile), ".meta");
            if (!File.Exists(file))
            {
                return null;
            }

            var parts = File.ReadAllText(file).Split('\n');
            if (parts.Length < 3 || !long.TryParse(parts[0], NumberStyles.Integer, CultureInfo.InvariantCulture, out var expires))
            {
                return null;
            }

            DateTimeOffset? lastModified = long.TryParse(parts[2], NumberStyles.Integer, CultureInfo.InvariantCulture, out var lm) ? DateTimeOffset.FromUnixTimeMilliseconds(lm) : null;
            return new TileMeta(DateTimeOffset.FromUnixTimeMilliseconds(expires), parts[1], lastModified);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return null;
        }
    }

    /// <summary>Keeps the cache under its size limit by removing the tiles saved longest ago.</summary>
    internal void TrimCache()
    {
        try
        {
            if (!Directory.Exists(CacheDirectory))
            {
                return;
            }

            var files = new DirectoryInfo(CacheDirectory).EnumerateFiles("*.tile", SearchOption.AllDirectories).OrderBy(f => f.LastWriteTimeUtc).ToList();
            var limit = (long)_settings.MaxCacheMegabytes * 1024 * 1024;
            var total = files.Sum(f => f.Length);
            foreach (var file in files)
            {
                if (total <= limit * 9 / 10)
                {
                    break;
                }

                total -= file.Length;
                file.Delete();
                File.Delete(Path.ChangeExtension(file.FullName, ".meta"));
            }
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            LogCacheWriteFailed(_logger, ex);
        }
    }

    private bool IsPaused()
    {
        lock (_pauseLock)
        {
            return _time.GetUtcNow() < _pausedUntil;
        }
    }

    private void Pause(TimeSpan duration)
    {
        lock (_pauseLock)
        {
            var until = _time.GetUtcNow() + duration;
            if (until > _pausedUntil)
            {
                _pausedUntil = until;
            }
        }
    }

    [LoggerMessage(EventId = 3201, Level = LogLevel.Information, Message = "Map tile server not reachable ({Reason}); using cached tiles for now")]
    private static partial void LogUnreachable(ILogger logger, string reason);

    [LoggerMessage(EventId = 3202, Level = LogLevel.Warning, Message = "Map tile server refused requests (HTTP {Status}); pausing tile downloads")]
    private static partial void LogRefused(ILogger logger, int status);

    [LoggerMessage(EventId = 3203, Level = LogLevel.Warning, Message = "Could not write to the map tile cache")]
    private static partial void LogCacheWriteFailed(ILogger logger, Exception exception);

    private readonly record struct TileMeta(DateTimeOffset ExpiresUtc, string ETag, DateTimeOffset? LastModifiedUtc);
}

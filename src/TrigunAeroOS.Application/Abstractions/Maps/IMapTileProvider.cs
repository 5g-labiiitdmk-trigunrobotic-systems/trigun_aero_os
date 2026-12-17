namespace TrigunAeroOS.Application.Abstractions.Maps;

/// <summary>A web-map tile in the usual XYZ (slippy map) numbering: zoom, column and row.</summary>
public readonly record struct TileId(int Zoom, int X, int Y)
{
    /// <summary>True when the column and row exist at this zoom.</summary>
    public bool IsValid => Zoom is >= 0 and <= 24 && X >= 0 && Y >= 0 && X < (1 << Zoom) && Y < (1 << Zoom);
}

/// <summary>
/// Street-map tiles for the map views (ADR-0018). Tiles come from a local cache first and are
/// downloaded only when missing or out of date, so places already viewed keep working offline.
/// </summary>
public interface IMapTileProvider
{
    /// <summary>False when the street map is turned off in settings.</summary>
    bool IsEnabled { get; }

    /// <summary>Highest zoom the tile server offers.</summary>
    int MaxZoom { get; }

    /// <summary>The credit that must be shown on the map, for example "© OpenStreetMap contributors".</summary>
    string Attribution { get; }

    /// <summary>Where the credit links to.</summary>
    string AttributionUrl { get; }

    /// <summary>The tile from the local cache, even if out of date, or null. Never uses the network.</summary>
    byte[]? TryGetCached(TileId tile);

    /// <summary>
    /// The tile: from the cache while it is fresh, otherwise downloaded (and cached). Falls back to
    /// an out-of-date cached copy when the network is not available; null when there is neither.
    /// </summary>
    Task<byte[]?> GetAsync(TileId tile, CancellationToken cancellationToken);
}

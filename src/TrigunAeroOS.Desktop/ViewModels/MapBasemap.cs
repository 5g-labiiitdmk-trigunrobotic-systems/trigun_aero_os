using System.IO;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using TrigunAeroOS.Application.Abstractions.Files;
using TrigunAeroOS.Application.Abstractions.Maps;

namespace TrigunAeroOS.Desktop.ViewModels;

/// <summary>
/// The map background shared by every map on screen (ADR-0018): the plain ground, or the
/// OpenStreetMap street map. Tiles come from <see cref="IMapTileProvider"/> (cache first, then
/// download) and are kept decoded in memory for drawing. <see cref="Changed"/> asks the maps to
/// redraw when the layer changes or a tile arrives. The choice is remembered per Windows user.
/// </summary>
public sealed partial class MapBasemap : ObservableObject
{
    private const int MemoryTiles = 600;
    private static readonly TimeSpan RetryAfter = TimeSpan.FromSeconds(60);

    private readonly IMapTileProvider _tiles;
    private readonly IUserPreferenceStore _preferences;
    private readonly Dictionary<TileId, LinkedListNode<(TileId Id, ImageSource Image)>> _images = [];
    private readonly LinkedList<(TileId Id, ImageSource Image)> _recent = new();
    private readonly Dictionary<TileId, DateTime> _requested = [];

    public MapBasemap(IMapTileProvider tiles, IUserPreferenceStore preferences)
    {
        ArgumentNullException.ThrowIfNull(tiles);
        ArgumentNullException.ThrowIfNull(preferences);
        _tiles = tiles;
        _preferences = preferences;
        IsStreet = tiles.IsEnabled && !string.Equals(preferences.Read(UserPreferenceKeys.MapLayer), "Plain", StringComparison.Ordinal);
    }

    /// <summary>Raised when the maps should redraw.</summary>
    public event EventHandler? Changed;

    /// <summary>False when the street map is turned off in settings.</summary>
    public bool IsAvailable => _tiles.IsEnabled;

    /// <summary>Why Street is not offered, for its tooltip.</summary>
    public string StreetHint => IsAvailable
        ? "OpenStreetMap street map. Needs the internet the first time; places you have viewed stay available offline."
        : "The street map is turned off in this installation's settings (MapTiles:Enabled).";

    public int MaxZoom => _tiles.MaxZoom;

    public string Attribution => _tiles.Attribution;

    public string AttributionUrl => _tiles.AttributionUrl;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsPlain))]
    public partial bool IsStreet { get; set; }

    public bool IsPlain => !IsStreet;

    partial void OnIsStreetChanged(bool value)
    {
        _preferences.Write(UserPreferenceKeys.MapLayer, value ? "Street" : "Plain");
        Changed?.Invoke(this, EventArgs.Empty);
    }

    [RelayCommand]
    private void ShowStreet() => IsStreet = IsAvailable;

    [RelayCommand]
    private void ShowPlain() => IsStreet = false;

    /// <summary>
    /// The tile's image if it is in memory or in the disk cache, or null. Either way, a download
    /// (or a freshness check) is started once, and <see cref="Changed"/> fires when it brings
    /// something new.
    /// </summary>
    public ImageSource? Get(TileId tile)
    {
        if (_images.TryGetValue(tile, out var node))
        {
            _recent.Remove(node);
            _recent.AddFirst(node);
            Request(tile);
            return node.Value.Image;
        }

        var image = Decode(_tiles.TryGetCached(tile));
        if (image is not null)
        {
            Remember(tile, image);
        }

        Request(tile);
        return image;
    }

    /// <summary>Only what is already in memory: used for coarser stand-ins while a tile loads, without asking for downloads.</summary>
    public ImageSource? Peek(TileId tile) => _images.TryGetValue(tile, out var node) ? node.Value.Image : null;

    private void Request(TileId tile)
    {
        var now = DateTime.UtcNow;
        if (_requested.TryGetValue(tile, out var at) && now - at < RetryAfter)
        {
            return;
        }

        _requested[tile] = now;
        _ = FetchAsync(tile);
    }

    private async Task FetchAsync(TileId tile)
    {
        byte[]? bytes;
        try
        {
            bytes = await _tiles.GetAsync(tile, CancellationToken.None).ConfigureAwait(true);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or OperationCanceledException)
        {
            return;
        }

        if (bytes is null)
        {
            return;
        }

        // A fresh tile stays requested for the session; only failures are retried.
        _requested[tile] = DateTime.MaxValue;
        if (Decode(bytes) is { } image)
        {
            if (_images.TryGetValue(tile, out var old))
            {
                _recent.Remove(old);
                _images.Remove(tile);
            }

            Remember(tile, image);
            Changed?.Invoke(this, EventArgs.Empty);
        }
    }

    private void Remember(TileId tile, ImageSource image)
    {
        var node = _recent.AddFirst((tile, image));
        _images[tile] = node;
        while (_recent.Count > MemoryTiles && _recent.Last is { } oldest)
        {
            _recent.RemoveLast();
            _images.Remove(oldest.Value.Id);
        }
    }

    private static BitmapImage? Decode(byte[]? bytes)
    {
        if (bytes is null || bytes.Length == 0)
        {
            return null;
        }

        try
        {
            var image = new BitmapImage();
            using var stream = new MemoryStream(bytes, writable: false);
            image.BeginInit();
            image.CacheOption = BitmapCacheOption.OnLoad;
            image.StreamSource = stream;
            image.EndInit();
            image.Freeze();
            return image;
        }
        catch (Exception ex) when (ex is NotSupportedException or FileFormatException or ArgumentException or InvalidOperationException)
        {
            return null;
        }
    }
}

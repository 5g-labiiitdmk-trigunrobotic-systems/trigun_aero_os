using System.Diagnostics;
using System.Globalization;
using System.Windows;
using System.Windows.Input;
using System.Windows.Media;
using TrigunAeroOS.Application.Abstractions.Maps;
using TrigunAeroOS.Application.Maps;
using TrigunAeroOS.Desktop.Presentation;
using TrigunAeroOS.Desktop.Themes;
using TrigunAeroOS.Desktop.ViewModels;

namespace TrigunAeroOS.Desktop.Controls;

/// <summary>
/// Draws geofences, the mission route, the recent track and the vehicle in the style of the
/// owner's design of 2026-12-15: plain ground tone, route in white dashes, flown track in the
/// accent colour, numbered waypoint discs, a square home marker, the inclusion fence as a
/// dash-dot line with the outside shaded, exclusion zones hatched red. Under it, the plain
/// ground or the OpenStreetMap street map with its credit (ADR-0018, <see cref="Basemap"/>).
/// The wheel or the zoom buttons zoom, dragging pans, <see cref="Fit"/> shows everything again,
/// and <see cref="CursorText"/> gives the position under the pointer.
/// </summary>
public sealed class MapView : FrameworkElement
{
    public static readonly DependencyProperty SceneProperty = DependencyProperty.Register(
        nameof(Scene), typeof(MapScene), typeof(MapView), new FrameworkPropertyMetadata(MapScene.Empty, FrameworkPropertyMetadataOptions.AffectsRender, (_, _) => CommandManager.InvalidateRequerySuggested()));

    /// <summary>Space kept clear at the bottom-left for the scale bar (above an overlay such as the flight-control strip).</summary>
    public static readonly DependencyProperty ScaleBarBottomProperty = DependencyProperty.Register(
        nameof(ScaleBarBottom), typeof(double), typeof(MapView), new FrameworkPropertyMetadata(10.0, FrameworkPropertyMetadataOptions.AffectsRender));

    /// <summary>Space kept clear around the drawing when fitting (room for overlays).</summary>
    public static readonly DependencyProperty FitMarginProperty = DependencyProperty.Register(
        nameof(FitMargin), typeof(Thickness), typeof(MapView), new FrameworkPropertyMetadata(new Thickness(40), FrameworkPropertyMetadataOptions.AffectsRender));

    /// <summary>Keeps the vehicle in the middle of the view while it moves.</summary>
    public static readonly DependencyProperty FollowVehicleProperty = DependencyProperty.Register(
        nameof(FollowVehicle), typeof(bool), typeof(MapView), new FrameworkPropertyMetadata(false, FrameworkPropertyMetadataOptions.AffectsRender));

    /// <summary>Space kept clear at the right for the map credit (a panel such as Mission Control's right column covers the map there).</summary>
    public static readonly DependencyProperty CreditRightProperty = DependencyProperty.Register(
        nameof(CreditRight), typeof(double), typeof(MapView), new FrameworkPropertyMetadata(10.0, FrameworkPropertyMetadataOptions.AffectsRender));

    /// <summary>The shared map background (plain or street).</summary>
    public static readonly DependencyProperty BasemapProperty = DependencyProperty.Register(
        nameof(Basemap), typeof(MapBasemap), typeof(MapView), new FrameworkPropertyMetadata(null, FrameworkPropertyMetadataOptions.AffectsRender, OnBasemapChanged));

    private static readonly DependencyPropertyKey CursorTextKey = DependencyProperty.RegisterReadOnly(
        nameof(CursorText), typeof(string), typeof(MapView), new PropertyMetadata("—"));

    public static readonly DependencyProperty CursorTextProperty = CursorTextKey.DependencyProperty;

    private const double MinZoom = 0.25;
    private const double MaxZoom = 64;
    private MapProjection? _projection;
    private double _zoom = 1;
    private Vector _pan;
    private Point? _dragFrom;
    private (double Latitude, double Longitude)? _centreOn;
    private Point? _pressedAt;
    private Rect _attributionBox = Rect.Empty;

    static MapView()
    {
        CommandManager.RegisterClassCommandBinding(typeof(MapView), new CommandBinding(ZoomInCommand, (s, _) => ((MapView)s).ZoomIn()));
        CommandManager.RegisterClassCommandBinding(typeof(MapView), new CommandBinding(ZoomOutCommand, (s, _) => ((MapView)s).ZoomOut()));
        CommandManager.RegisterClassCommandBinding(typeof(MapView), new CommandBinding(FitCommand, (s, _) => ((MapView)s).Fit()));
        CommandManager.RegisterClassCommandBinding(typeof(MapView), new CommandBinding(
            CentreOnHomeCommand, (s, _) => ((MapView)s).CentreOnHome(), (s, e) => e.CanExecute = ((MapView)s).Scene is { } scene && (scene.Home is not null || scene.Waypoints.Count > 0)));
    }

    public MapView()
    {
        // Everything is drawn by hand, so keep it inside the panel.
        ClipToBounds = true;
        Focusable = false;
        Loaded += (_, _) =>
        {
            ThemeManager.ThemeChanged += OnThemeChanged;
            if (Basemap is { } map)
            {
                map.Changed -= OnBasemapContentChanged;
                map.Changed += OnBasemapContentChanged;
            }
        };
        Unloaded += (_, _) =>
        {
            ThemeManager.ThemeChanged -= OnThemeChanged;
            if (Basemap is { } map)
            {
                map.Changed -= OnBasemapContentChanged;
            }
        };
    }

    public static RoutedCommand ZoomInCommand { get; } = new(nameof(ZoomInCommand), typeof(MapView));

    public static RoutedCommand ZoomOutCommand { get; } = new(nameof(ZoomOutCommand), typeof(MapView));

    public static RoutedCommand FitCommand { get; } = new(nameof(FitCommand), typeof(MapView));

    public static RoutedCommand CentreOnHomeCommand { get; } = new(nameof(CentreOnHomeCommand), typeof(MapView));

    public bool FollowVehicle
    {
        get => (bool)GetValue(FollowVehicleProperty);
        set => SetValue(FollowVehicleProperty, value);
    }

    public double CreditRight
    {
        get => (double)GetValue(CreditRightProperty);
        set => SetValue(CreditRightProperty, value);
    }

    public MapBasemap? Basemap
    {
        get => (MapBasemap?)GetValue(BasemapProperty);
        set => SetValue(BasemapProperty, value);
    }

    public MapScene Scene
    {
        get => (MapScene)GetValue(SceneProperty);
        set => SetValue(SceneProperty, value);
    }

    public double ScaleBarBottom
    {
        get => (double)GetValue(ScaleBarBottomProperty);
        set => SetValue(ScaleBarBottomProperty, value);
    }

    public Thickness FitMargin
    {
        get => (Thickness)GetValue(FitMarginProperty);
        set => SetValue(FitMarginProperty, value);
    }

    /// <summary>"15.76567° N  78.14694° E" under the pointer, or "—".</summary>
    public string CursorText => (string)GetValue(CursorTextProperty);

    public void ZoomIn() => ZoomAround(new Point(ActualWidth / 2, ActualHeight / 2), 1.5);

    public void ZoomOut() => ZoomAround(new Point(ActualWidth / 2, ActualHeight / 2), 1 / 1.5);

    /// <summary>Back to showing every zone, waypoint, the track and the vehicle.</summary>
    public void Fit()
    {
        _zoom = 1;
        _pan = default;
        InvalidateVisual();
    }
    /// <summary>Moves the view so the home point (or, without one, the first waypoint) is in the middle.</summary>
    /// <summary>Moves the view so the home point (the first waypoint) is in the middle.</summary>
    public void CentreOnHome()
    {
        var point = Scene?.Home ?? (Scene?.Waypoints.Count > 0 ? Scene.Waypoints[0] : null);
        if (point is not null)
        {
            _centreOn = point;
            InvalidateVisual();
        }
    }

    protected override void OnMouseWheel(MouseWheelEventArgs e)
    {
        ArgumentNullException.ThrowIfNull(e);
        base.OnMouseWheel(e);
        ZoomAround(e.GetPosition(this), e.Delta > 0 ? 1.25 : 0.8);
        e.Handled = true;
    }

    protected override void OnMouseLeftButtonDown(MouseButtonEventArgs e)
    {
        ArgumentNullException.ThrowIfNull(e);
        base.OnMouseLeftButtonDown(e);
        _dragFrom = e.GetPosition(this);
        _pressedAt = _dragFrom;
        CaptureMouse();
    }

    protected override void OnMouseLeftButtonUp(MouseButtonEventArgs e)
    {
        ArgumentNullException.ThrowIfNull(e);
        base.OnMouseLeftButtonUp(e);
        var at = e.GetPosition(this);
        var clicked = _pressedAt is { } down && (at - down).Length < 4;
        _dragFrom = null;
        _pressedAt = null;
        ReleaseMouseCapture();

        // The map credit links to the data source's copyright page, as OpenStreetMap asks.
        if (clicked && _attributionBox.Contains(at) && Basemap is { } map && Uri.TryCreate(map.AttributionUrl, UriKind.Absolute, out var link) && link.Scheme == Uri.UriSchemeHttps)
        {
            try
            {
                Process.Start(new ProcessStartInfo(link.AbsoluteUri) { UseShellExecute = true })?.Dispose();
            }
            catch (Exception ex) when (ex is System.ComponentModel.Win32Exception or InvalidOperationException)
            {
                // No browser: the credit is still shown.
            }
        }
    }

    protected override void OnMouseMove(MouseEventArgs e)
    {
        ArgumentNullException.ThrowIfNull(e);
        base.OnMouseMove(e);
        var at = e.GetPosition(this);
        if (_dragFrom is { } from && e.LeftButton == MouseButtonState.Pressed)
        {
            _pan += at - from;
            _dragFrom = at;
            InvalidateVisual();
        }

        if (_projection is { } projection)
        {
            var base_ = ToBase(at);
            var (lat, lon) = projection.ToGeo(base_.X, base_.Y);
            SetValue(CursorTextKey, Display.Latitude(lat) + "  " + Display.Longitude(lon));
        }
    }

    protected override void OnMouseLeave(MouseEventArgs e)
    {
        base.OnMouseLeave(e);
        SetValue(CursorTextKey, "—");
    }

    protected override HitTestResult? HitTestCore(PointHitTestParameters hitTestParameters) =>
        new PointHitTestResult(this, hitTestParameters?.HitPoint ?? default);

    protected override void OnRender(DrawingContext drawingContext)
    {
        ArgumentNullException.ThrowIfNull(drawingContext);
        var dc = drawingContext;
        var b = new Palette(this);
        var size = new Rect(0, 0, ActualWidth, ActualHeight);
        dc.DrawRectangle(b.Ground, null, size);
        _attributionBox = Rect.Empty;

        var scene = Scene ?? MapScene.Empty;
        var m = FitMargin;
        _projection = MapProjection.Fit(scene.AllPoints, Math.Max(0, ActualWidth - m.Left - m.Right), Math.Max(0, ActualHeight - m.Top - m.Bottom), 0);
        var street = Basemap is { IsStreet: true, IsAvailable: true } map ? map : null;
        if (_projection is null || street is null)
        {
            // A quiet 80 px grid in the contour colour, so the plain ground still reads as a map.
            var grid = new Pen(b.Contour, 1);
            for (var x = 0.0; x < ActualWidth; x += 80)
            {
                dc.DrawLine(grid, new Point(x + 0.5, 0), new Point(x + 0.5, ActualHeight));
            }

            for (var y = 0.0; y < ActualHeight; y += 80)
            {
                dc.DrawLine(grid, new Point(0, y + 0.5), new Point(ActualWidth, y + 0.5));
            }
        }

        if (_projection is null)
        {
            DrawNote(dc, b, "No mission, geofence or position to show yet.", new Point(ActualWidth / 2, ActualHeight / 2), centred: true);
            DrawBasemapNote(dc, b);
            return;
        }

        var projection = _projection;
        Point Fitted((double Latitude, double Longitude) c)
        {
            var v = projection.ToView(c.Latitude, c.Longitude);
            return new Point(v.X + m.Left, v.Y + m.Top);
        }

        var keepCentred = FollowVehicle && scene.Vehicle is not null ? scene.Vehicle : _centreOn;
        _centreOn = null;
        if (keepCentred is { } target)
        {
            var centre = new Point(ActualWidth / 2, ActualHeight / 2);
            _pan = -((Fitted(target) - centre) * _zoom);
        }

        Point P((double Latitude, double Longitude) c)
        {
            var v = projection.ToView(c.Latitude, c.Longitude);
            return ToScreen(new Point(v.X + m.Left, v.Y + m.Top));
        }

        if (street is not null)
        {
            DrawTiles(dc, b, street, projection, P);
        }

        DrawZones(dc, b, scene, P);

        // Flown track: accent, over a halo so it reads on any ground.
        var track = scene.Track.Select(P).ToList();
        DrawPolyline(dc, track, new Pen(b.Halo, 5) { LineJoin = PenLineJoin.Round }, 0.7);
        DrawPolyline(dc, track, new Pen(b.Accent, 2.5) { LineJoin = PenLineJoin.Round }, 1);

        // Planned route: white dashes, then the numbered waypoint discs.
        var route = scene.Waypoints.Select(P).ToList();
        DrawPolyline(dc, route, new Pen(b.Halo, 4.5) { LineJoin = PenLineJoin.Round }, 0.7);
        DrawPolyline(dc, route, new Pen(b.Primary, 1.6) { DashStyle = new DashStyle([7 / 1.6, 5 / 1.6], 0) }, 1);
        for (var i = 0; i < route.Count; i++)
        {
            dc.DrawEllipse(b.Panel, new Pen(b.Primary, 1.5), route[i], 10.5, 10.5);
            Label(dc, (i + 1).ToString(CultureInfo.InvariantCulture), route[i], 11, b.Primary, FontWeights.SemiBold);
        }

        // Home (first position on this connection) as a square, only when there is one.
        if (scene.Home is { } homePoint)
        {
            var at = P(homePoint);
            dc.DrawRectangle(b.Panel, new Pen(b.Primary, 1.5), new Rect(at.X - 10, at.Y - 10, 20, 20));
            Label(dc, "H", at, 12, b.Primary, FontWeights.SemiBold);
            Label(dc, "HOME", new Point(at.X, at.Y + 21), 10, b.Primary, FontWeights.SemiBold, b.Halo);
        }

        if (scene.Vehicle is { } vehicle)
        {
            var at = P(vehicle);
            var heading = scene.VehicleHeadingDegrees ?? 0;
            dc.PushTransform(new RotateTransform(heading, at.X, at.Y));
            if (scene.VehicleHeadingDegrees is not null)
            {
                dc.PushOpacity(0.8);
                dc.DrawLine(new Pen(b.Primary, 1) { DashStyle = new DashStyle([3, 3], 0) }, new Point(at.X, at.Y - 16), new Point(at.X, at.Y - 58));
                dc.Pop();
            }

            var arrow = new StreamGeometry();
            using (var g = arrow.Open())
            {
                g.BeginFigure(new Point(at.X, at.Y - 15), true, true);
                g.PolyLineTo([new Point(at.X + 10, at.Y + 12), new Point(at.X, at.Y + 6), new Point(at.X - 10, at.Y + 12)], true, true);
            }

            arrow.Freeze();
            dc.DrawGeometry(b.Accent, new Pen(b.Halo, 2) { LineJoin = PenLineJoin.Round }, arrow);
            dc.Pop();
        }

        DrawScaleBar(dc, b);
        DrawBasemapNote(dc, b);
    }

    private void DrawZones(DrawingContext dc, Palette b, MapScene scene, Func<(double, double), Point> p)
    {
        var inclusion = scene.Zones.Where(z => !z.IsExclusion && z.Exterior.Count >= 3).ToList();
        if (inclusion.Count > 0)
        {
            // Shade everything outside the inclusion zones.
            var outside = new GeometryGroup { FillRule = FillRule.EvenOdd };
            outside.Children.Add(new RectangleGeometry(new Rect(-10, -10, ActualWidth + 20, ActualHeight + 20)));
            foreach (var zone in inclusion)
            {
                outside.Children.Add(Ring(zone.Exterior, p));
            }

            dc.DrawGeometry(b.Outside, null, outside);
            foreach (var zone in inclusion)
            {
                var ring = Ring(zone.Exterior, p);
                dc.PushOpacity(0.7);
                dc.DrawGeometry(null, new Pen(b.Halo, 4), ring);
                dc.Pop();
                dc.DrawGeometry(null, new Pen(b.Primary, 1.5) { DashStyle = new DashStyle([10 / 1.5, 5 / 1.5, 2 / 1.5, 5 / 1.5], 0) }, ring);
            }
        }

        foreach (var zone in scene.Zones.Where(z => z.IsExclusion && z.Exterior.Count >= 3))
        {
            var ring = Ring(zone.Exterior, p);
            dc.DrawGeometry(b.CriticalTint, new Pen(b.Critical, 1.5), ring);
            dc.PushClip(ring);
            var bounds = ring.Bounds;
            var hatch = new Pen(b.Critical, 1);
            dc.PushOpacity(0.55);
            for (var x = bounds.Left - bounds.Height; x < bounds.Right; x += 7)
            {
                dc.DrawLine(hatch, new Point(x, bounds.Bottom), new Point(x + bounds.Height, bounds.Top));
            }

            dc.Pop();
            dc.Pop();
            Label(dc, zone.Name, new Point(bounds.Left + (bounds.Width / 2), bounds.Top + (bounds.Height / 2)), 10, b.Primary, FontWeights.SemiBold, b.Halo);
        }
    }

    private static StreamGeometry Ring(IReadOnlyList<(double Latitude, double Longitude)> ring, Func<(double, double), Point> p)
    {
        var geometry = new StreamGeometry();
        using (var g = geometry.Open())
        {
            g.BeginFigure(p(ring[0]), isFilled: true, isClosed: true);
            g.PolyLineTo([.. ring.Skip(1).Select(c => p(c))], isStroked: true, isSmoothJoin: false);
        }

        geometry.Freeze();
        return geometry;
    }

    /// <summary>
    /// The street-map tiles under everything else. Each tile's corners go through the same
    /// projection as the mission, so the street map and the overlays line up. While a tile loads,
    /// a coarser tile already in memory stands in for it. A wash of the ground colour keeps the
    /// white route and labels readable on the bright map.
    /// </summary>
    private void DrawTiles(DrawingContext dc, Palette b, MapBasemap map, MapProjection projection, Func<(double, double), Point> p)
    {
        (double Latitude, double Longitude) GeoAt(Point screen)
        {
            var at = ToBase(screen);
            return projection.ToGeo(at.X, at.Y);
        }

        var northWest = GeoAt(new Point(0, 0));
        var southEast = GeoAt(new Point(ActualWidth, ActualHeight));
        var middleLatitude = (northWest.Latitude + southEast.Latitude) / 2;
        var dpi = VisualTreeHelper.GetDpi(this).DpiScaleX;
        var zoom = WebMercator.ZoomFor(projection.MetersPerPixel / _zoom / Math.Max(1, dpi), middleLatitude, map.MaxZoom);

        int x0, x1, y0, y1;
        while (true)
        {
            var last = (1 << zoom) - 1;
            x0 = Math.Clamp((int)Math.Floor(WebMercator.TileX(northWest.Longitude, zoom)), 0, last);
            x1 = Math.Clamp((int)Math.Floor(WebMercator.TileX(southEast.Longitude, zoom)), 0, last);
            y0 = Math.Clamp((int)Math.Floor(WebMercator.TileY(northWest.Latitude, zoom)), 0, last);
            y1 = Math.Clamp((int)Math.Floor(WebMercator.TileY(southEast.Latitude, zoom)), 0, last);

            // Never ask for a screenful of tiny tiles (a very wide view): use a coarser zoom.
            if ((x1 - x0 + 1) * (y1 - y0 + 1) <= 48 || zoom == 0)
            {
                break;
            }

            zoom--;
        }

        Rect TileRect(int z, int x, int y)
        {
            var nw = p((WebMercator.Latitude(y, z), WebMercator.Longitude(x, z)));
            var se = p((WebMercator.Latitude(y + 1, z), WebMercator.Longitude(x + 1, z)));
            return new Rect(nw, se);
        }

        for (var y = y0; y <= y1; y++)
        {
            for (var x = x0; x <= x1; x++)
            {
                var rect = TileRect(zoom, x, y);
                rect.Inflate(0.5, 0.5); // no hairline seams between tiles
                if (map.Get(new TileId(zoom, x, y)) is { } image)
                {
                    dc.DrawImage(image, rect);
                    continue;
                }

                for (var up = 1; up <= 4 && zoom - up >= 0; up++)
                {
                    var parent = new TileId(zoom - up, x >> up, y >> up);
                    if (map.Peek(parent) is { } stand)
                    {
                        dc.PushClip(new RectangleGeometry(rect));
                        dc.DrawImage(stand, TileRect(parent.Zoom, parent.X, parent.Y));
                        dc.Pop();
                        break;
                    }
                }
            }
        }

        dc.PushOpacity(ThemeManager.IsLight ? 0.12 : 0.38);
        dc.DrawRectangle(b.Ground, null, new Rect(0, 0, ActualWidth, ActualHeight));
        dc.Pop();
    }

    /// <summary>
    /// Bottom right: the street map's credit (required by OpenStreetMap; it links to the
    /// copyright page), or a note when the street map is turned off. Above the scale bar on a
    /// narrow map, so the two never overlap.
    /// </summary>
    private void DrawBasemapNote(DrawingContext dc, Palette b)
    {
        var above = ActualWidth < 560 ? 30 : 0;
        var bottom = ActualHeight - ScaleBarBottom - 16 - above;
        if (Basemap is { IsStreet: true, IsAvailable: true } map)
        {
            var text = Text(map.Attribution, 10.5, b.Primary, FontWeights.Normal, mono: false);
            text.MaxTextWidth = Math.Max(1, ActualWidth - 24);
            text.MaxLineCount = 1;
            text.Trimming = TextTrimming.CharacterEllipsis;
            var box = new Rect(ActualWidth - CreditRight - text.Width - 8, bottom - 3, text.Width + 10, text.Height + 4);
            dc.PushOpacity(0.85);
            dc.DrawRoundedRectangle(b.Panel, null, box, 2, 2);
            dc.Pop();
            dc.DrawText(text, new Point(box.X + 5, box.Y + 2));
            _attributionBox = box;
        }
        else if (Basemap is { IsAvailable: false })
        {
            DrawNote(dc, b, "Street map turned off in settings", new Point(ActualWidth - CreditRight, bottom), centred: false, right: true);
        }
    }

    private void DrawScaleBar(DrawingContext dc, Palette b)
    {
        if (_projection is not { MetersPerPixel: > 0 } p)
        {
            return;
        }

        var metersPerPixel = p.MetersPerPixel / _zoom;
        var meters = NiceLength(metersPerPixel * 130);
        var pixels = meters / metersPerPixel;
        var bottom = ActualHeight - ScaleBarBottom;
        var label = meters >= 1000 ? (meters / 1000).ToString("0.#", CultureInfo.InvariantCulture) + " km" : meters.ToString("0", CultureInfo.InvariantCulture) + " m";
        var text = Text(label, 11, b.Primary, FontWeights.Normal, mono: true);
        var box = new Rect(10, bottom - 26, text.Width + 10, 17);
        dc.DrawRoundedRectangle(b.Panel, new Pen(b.Hairline, 1), box, 2, 2);
        dc.DrawText(text, new Point(15, bottom - 25));
        var bracket = new StreamGeometry();
        using (var g = bracket.Open())
        {
            g.BeginFigure(new Point(11, bottom - 7), false, false);
            g.PolyLineTo([new Point(11, bottom - 1), new Point(11 + pixels, bottom - 1), new Point(11 + pixels, bottom - 7)], true, false);
        }

        bracket.Freeze();
        dc.DrawGeometry(null, new Pen(b.Primary, 2), bracket);
    }

    private void DrawNote(DrawingContext dc, Palette b, string note, Point at, bool centred, bool right = false)
    {
        var text = Text(note, centred ? 12 : 10.5, b.Tertiary, FontWeights.Normal, mono: false);
        text.MaxTextWidth = Math.Max(1, ActualWidth - 24);
        text.MaxLineCount = 1;
        text.Trimming = TextTrimming.CharacterEllipsis;
        var x = centred ? at.X - (text.Width / 2) : right ? at.X - text.Width : at.X;
        dc.DrawText(text, new Point(Math.Max(10, x), at.Y));
    }

    private void Label(DrawingContext dc, string label, Point centre, double size, Brush brush, FontWeight weight, Brush? halo = null)
    {
        var text = Text(label, size, brush, weight, mono: true);
        var origin = new Point(centre.X - (text.Width / 2), centre.Y - (text.Height / 2));
        if (halo is not null)
        {
            var outline = text.BuildGeometry(origin);
            dc.DrawGeometry(null, new Pen(halo, 3) { LineJoin = PenLineJoin.Round }, outline);
        }

        dc.DrawText(text, origin);
    }

    private static void DrawPolyline(DrawingContext dc, List<Point> points, Pen pen, double opacity)
    {
        if (points.Count < 2)
        {
            return;
        }

        var line = new StreamGeometry();
        using (var g = line.Open())
        {
            g.BeginFigure(points[0], false, false);
            g.PolyLineTo([.. points.Skip(1)], true, true);
        }

        line.Freeze();
        dc.PushOpacity(opacity);
        dc.DrawGeometry(null, pen, line);
        dc.Pop();
    }

    private void ZoomAround(Point at, double factor)
    {
        var zoom = Math.Clamp(_zoom * factor, MinZoom, MaxZoom);
        var applied = zoom / _zoom;
        var centre = new Point(ActualWidth / 2, ActualHeight / 2);

        // Keep the point under the pointer where it is.
        _pan = ((_pan + (centre - at)) * applied) - (centre - at);
        _zoom = zoom;
        InvalidateVisual();
    }

    private Point ToScreen(Point fitted)
    {
        var centre = new Point(ActualWidth / 2, ActualHeight / 2);
        return centre + ((fitted - centre) * _zoom) + _pan;
    }

    private Point ToBase(Point screen)
    {
        var centre = new Point(ActualWidth / 2, ActualHeight / 2);
        var fitted = centre + ((screen - centre - _pan) / _zoom);
        return new Point(fitted.X - FitMargin.Left, fitted.Y - FitMargin.Top);
    }

    private static double NiceLength(double meters)
    {
        var magnitude = Math.Pow(10, Math.Floor(Math.Log10(Math.Max(meters, 1))));
        var leading = meters / magnitude;
        return (leading >= 5 ? 5 : leading >= 2 ? 2 : 1) * magnitude;
    }

    private FormattedText Text(string text, double size, Brush brush, FontWeight weight, bool mono)
    {
        var family = (FontFamily?)TryFindResource(mono ? "Font.Mono" : "Font.Sans") ?? new FontFamily(mono ? "Consolas" : "Segoe UI");
        return new(text, CultureInfo.CurrentCulture, FlowDirection.LeftToRight, new Typeface(family, FontStyles.Normal, weight, FontStretches.Normal), size, brush, VisualTreeHelper.GetDpi(this).PixelsPerDip);
    }

    private void OnThemeChanged(object? sender, EventArgs e) => InvalidateVisual();

    private void OnBasemapContentChanged(object? sender, EventArgs e) => InvalidateVisual();

    private static void OnBasemapChanged(DependencyObject d, DependencyPropertyChangedEventArgs e)
    {
        var view = (MapView)d;
        if (e.OldValue is MapBasemap old)
        {
            old.Changed -= view.OnBasemapContentChanged;
        }

        if (e.NewValue is MapBasemap map && view.IsLoaded)
        {
            map.Changed += view.OnBasemapContentChanged;
        }
    }

    /// <summary>The palette brushes, read at draw time so a theme switch shows on the next frame.</summary>
    private readonly struct Palette(FrameworkElement owner)
    {
        public Brush Ground { get; } = Find(owner, "Brush.Map.Base");

        public Brush Contour { get; } = Find(owner, "Brush.Map.Contour");

        public Brush Outside { get; } = Find(owner, "Brush.Map.OutsideFence");

        public Brush Halo { get; } = Find(owner, "Brush.Map.Halo");

        public Brush Panel { get; } = Find(owner, "Brush.Bg.Panel");

        public Brush Hairline { get; } = Find(owner, "Brush.Border.Hairline");

        public Brush Primary { get; } = Find(owner, "Brush.Text.Primary");

        public Brush Tertiary { get; } = Find(owner, "Brush.Text.Tertiary");

        public Brush Accent { get; } = Find(owner, "Brush.Accent");

        public Brush Critical { get; } = Find(owner, "Brush.Status.Critical.Fill");

        public Brush CriticalTint { get; } = Find(owner, "Brush.Status.Critical.Tint");

        private static Brush Find(FrameworkElement owner, string key) => owner.TryFindResource(key) as Brush ?? Brushes.Gray;
    }
}

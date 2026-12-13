using System.Globalization;
using System.Windows;
using System.Windows.Media;
using TrigunAeroOS.Desktop.Presentation;

namespace TrigunAeroOS.Desktop.Controls;

/// <summary>
/// Draws geofences, the mission route, the recent track and the vehicle on a plain background.
/// There is no basemap: map tiles need an approved offline source (ADR-0006 item 5), so the
/// view says so instead of showing imagery it does not have.
/// </summary>
public sealed class MapView : FrameworkElement
{
    public static readonly DependencyProperty SceneProperty = DependencyProperty.Register(
        nameof(Scene), typeof(MapScene), typeof(MapView), new FrameworkPropertyMetadata(MapScene.Empty, FrameworkPropertyMetadataOptions.AffectsRender));

    private static readonly Brush Background = Freeze(new LinearGradientBrush(Color.FromRgb(0xE3, 0xF1, 0xE6), Color.FromRgb(0xD5, 0xE8, 0xF0), 45));
    private static readonly Pen GridPen = Freeze(new Pen(Freeze(new SolidColorBrush(Color.FromArgb(0x30, 0x4B, 0x55, 0x63))), 0.5));
    private static readonly Brush InclusionFill = Freeze(new SolidColorBrush(Color.FromArgb(0x33, 0x19, 0xC3, 0xD6)));
    private static readonly Pen InclusionPen = Freeze(new Pen(Freeze(new SolidColorBrush(Color.FromRgb(0x19, 0xC3, 0xD6))), 2) { DashStyle = DashStyles.Dash });
    private static readonly Brush ExclusionFill = Freeze(new SolidColorBrush(Color.FromArgb(0x33, 0xE5, 0x48, 0x4D)));
    private static readonly Pen ExclusionPen = Freeze(new Pen(Freeze(new SolidColorBrush(Color.FromRgb(0xE5, 0x48, 0x4D))), 2));
    private static readonly Pen RoutePen = Freeze(new Pen(Freeze(new SolidColorBrush(Color.FromRgb(0x2D, 0xD4, 0xBF))), 3));
    private static readonly Pen TrackPen = Freeze(new Pen(Freeze(new SolidColorBrush(Color.FromArgb(0xCC, 0x5B, 0x4C, 0xF0))), 2));
    private static readonly Brush WaypointFill = Freeze(new SolidColorBrush(Color.FromRgb(0x25, 0x63, 0xEB)));
    private static readonly Brush HomeFill = Freeze(new SolidColorBrush(Color.FromRgb(0x22, 0xA4, 0x5D)));
    private static readonly Brush VehicleFill = Freeze(new SolidColorBrush(Color.FromRgb(0x5B, 0x4C, 0xF0)));
    private static readonly Pen WhitePen = Freeze(new Pen(Brushes.White, 2));
    private static readonly Typeface LabelFace = new("Segoe UI");

    public MapView()
    {
        // Everything is drawn by hand, so keep it inside the card.
        ClipToBounds = true;
    }

    public MapScene Scene
    {
        get => (MapScene)GetValue(SceneProperty);
        set => SetValue(SceneProperty, value);
    }

    protected override void OnRender(DrawingContext drawingContext)
    {
        ArgumentNullException.ThrowIfNull(drawingContext);
        var size = new Rect(0, 0, ActualWidth, ActualHeight);
        drawingContext.DrawRectangle(Background, null, size);
        for (var x = 0.0; x < ActualWidth; x += 40)
        {
            drawingContext.DrawLine(GridPen, new Point(x, 0), new Point(x, ActualHeight));
        }

        for (var y = 0.0; y < ActualHeight; y += 40)
        {
            drawingContext.DrawLine(GridPen, new Point(0, y), new Point(ActualWidth, y));
        }

        var scene = Scene ?? MapScene.Empty;
        var projection = MapProjection.Fit(scene.AllPoints, ActualWidth, ActualHeight, 40);
        if (projection is null)
        {
            DrawText(drawingContext, "No mission, geofence or position to show yet.", new Point(16, 16), 13, Brushes.DimGray);
            DrawFooter(drawingContext, null);
            return;
        }

        Point P((double Latitude, double Longitude) c)
        {
            var v = projection.ToView(c.Latitude, c.Longitude);
            return new Point(v.X, v.Y);
        }

        foreach (var zone in scene.Zones)
        {
            var geometry = new StreamGeometry { FillRule = FillRule.EvenOdd };
            using (var g = geometry.Open())
            {
                foreach (var ring in new[] { zone.Exterior }.Concat(zone.Holes))
                {
                    if (ring.Count < 3)
                    {
                        continue;
                    }

                    g.BeginFigure(P(ring[0]), isFilled: true, isClosed: true);
                    g.PolyLineTo([.. ring.Skip(1).Select(P)], isStroked: true, isSmoothJoin: false);
                }
            }

            geometry.Freeze();
            drawingContext.DrawGeometry(zone.IsExclusion ? ExclusionFill : InclusionFill, zone.IsExclusion ? ExclusionPen : InclusionPen, geometry);
        }

        DrawPolyline(drawingContext, scene.Track.Select(P).ToList(), TrackPen);
        var route = scene.Waypoints.Select(P).ToList();
        DrawPolyline(drawingContext, route, RoutePen);
        for (var i = 0; i < route.Count; i++)
        {
            drawingContext.DrawEllipse(i == 0 ? HomeFill : WaypointFill, WhitePen, route[i], 11, 11);
            var label = i == 0 ? "H" : i.ToString(CultureInfo.CurrentCulture);
            var text = Text(label, 11, Brushes.White, FontWeights.Bold);
            drawingContext.DrawText(text, new Point(route[i].X - (text.Width / 2), route[i].Y - (text.Height / 2)));
        }

        if (scene.Vehicle is { } vehicle)
        {
            var at = P(vehicle);
            var heading = scene.VehicleHeadingDegrees ?? 0;
            drawingContext.PushTransform(new RotateTransform(heading, at.X, at.Y));
            var arrow = new StreamGeometry();
            using (var g = arrow.Open())
            {
                g.BeginFigure(new Point(at.X, at.Y - 14), true, true);
                g.PolyLineTo([new Point(at.X + 10, at.Y + 10), new Point(at.X, at.Y + 4), new Point(at.X - 10, at.Y + 10)], true, false);
            }

            arrow.Freeze();
            drawingContext.DrawGeometry(VehicleFill, WhitePen, arrow);
            drawingContext.Pop();
        }

        DrawFooter(drawingContext, projection);
    }

    private static void DrawPolyline(DrawingContext dc, List<Point> points, Pen pen)
    {
        for (var i = 1; i < points.Count; i++)
        {
            dc.DrawLine(pen, points[i - 1], points[i]);
        }
    }

    private void DrawFooter(DrawingContext dc, MapProjection? projection)
    {
        var notice = Text("No basemap: map tiles need an approved offline source", 11, Brushes.DimGray, FontWeights.Normal);
        notice.MaxTextWidth = Math.Max(1, ActualWidth - 24);
        notice.MaxLineCount = 1;
        notice.Trimming = TextTrimming.CharacterEllipsis;
        dc.DrawText(notice, new Point(12, ActualHeight - 22));
        if (projection is { MetersPerPixel: > 0 } p)
        {
            var meters = NiceLength(p.MetersPerPixel * 100);
            var pixels = meters / p.MetersPerPixel;
            var y = ActualHeight - 40;
            dc.DrawLine(new Pen(Brushes.Black, 2), new Point(12, y), new Point(12 + pixels, y));
            DrawText(dc, meters >= 1000 ? (meters / 1000).ToString("0.#", CultureInfo.CurrentCulture) + " km" : meters.ToString("0", CultureInfo.CurrentCulture) + " m", new Point(12, y - 18), 11, Brushes.Black);
        }
    }

    private static double NiceLength(double meters)
    {
        var magnitude = Math.Pow(10, Math.Floor(Math.Log10(Math.Max(meters, 1))));
        var leading = meters / magnitude;
        return (leading >= 5 ? 5 : leading >= 2 ? 2 : 1) * magnitude;
    }

    private void DrawText(DrawingContext dc, string text, Point at, double size, Brush brush) =>
        dc.DrawText(Text(text, size, brush, FontWeights.Normal), at);

    private FormattedText Text(string text, double size, Brush brush, FontWeight weight) =>
        new(text, CultureInfo.CurrentCulture, FlowDirection.LeftToRight, new Typeface(LabelFace.FontFamily, FontStyles.Normal, weight, FontStretches.Normal), size, brush, VisualTreeHelper.GetDpi(this).PixelsPerDip);

    private static T Freeze<T>(T freezable)
        where T : Freezable
    {
        freezable.Freeze();
        return freezable;
    }
}

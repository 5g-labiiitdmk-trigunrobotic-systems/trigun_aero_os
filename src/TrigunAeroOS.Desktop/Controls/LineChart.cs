using System.Globalization;
using System.Windows;
using System.Windows.Media;
using TrigunAeroOS.Desktop.Themes;

namespace TrigunAeroOS.Desktop.Controls;

/// <summary>
/// A plain line chart in the style of the owner's design of 2026-12-15: hairline grid, mono
/// axis labels, one series in the accent colour (or a second / third series colour), an optional
/// tinted area, optional point markers with numbers (waypoints) and an optional dashed amber
/// limit line. Values are drawn evenly spaced along the x axis.
/// </summary>
public sealed class LineChart : FrameworkElement
{
    public static readonly DependencyProperty ValuesProperty = DependencyProperty.Register(
        nameof(Values), typeof(IReadOnlyList<double>), typeof(LineChart), new FrameworkPropertyMetadata(Array.Empty<double>(), FrameworkPropertyMetadataOptions.AffectsRender));

    public static readonly DependencyProperty UnitProperty = DependencyProperty.Register(
        nameof(Unit), typeof(string), typeof(LineChart), new FrameworkPropertyMetadata("m", FrameworkPropertyMetadataOptions.AffectsRender));

    /// <summary>"Accent" (default), "Series2" or "Series3": the palette colour of the line.</summary>
    public static readonly DependencyProperty SeriesProperty = DependencyProperty.Register(
        nameof(Series), typeof(string), typeof(LineChart), new FrameworkPropertyMetadata("Accent", FrameworkPropertyMetadataOptions.AffectsRender));

    public static readonly DependencyProperty FillAreaProperty = DependencyProperty.Register(
        nameof(FillArea), typeof(bool), typeof(LineChart), new FrameworkPropertyMetadata(true, FrameworkPropertyMetadataOptions.AffectsRender));

    /// <summary>Draws a numbered marker on every value (the planner's waypoints).</summary>
    public static readonly DependencyProperty ShowPointsProperty = DependencyProperty.Register(
        nameof(ShowPoints), typeof(bool), typeof(LineChart), new FrameworkPropertyMetadata(false, FrameworkPropertyMetadataOptions.AffectsRender));

    public static readonly DependencyProperty LimitProperty = DependencyProperty.Register(
        nameof(Limit), typeof(double?), typeof(LineChart), new FrameworkPropertyMetadata(null, FrameworkPropertyMetadataOptions.AffectsRender));

    public static readonly DependencyProperty LimitLabelProperty = DependencyProperty.Register(
        nameof(LimitLabel), typeof(string), typeof(LineChart), new FrameworkPropertyMetadata(string.Empty, FrameworkPropertyMetadataOptions.AffectsRender));

    public static readonly DependencyProperty EmptyTextProperty = DependencyProperty.Register(
        nameof(EmptyText), typeof(string), typeof(LineChart), new FrameworkPropertyMetadata("No data yet", FrameworkPropertyMetadataOptions.AffectsRender));

    public LineChart()
    {
        ClipToBounds = true;
        Loaded += (_, _) => ThemeManager.ThemeChanged += OnThemeChanged;
        Unloaded += (_, _) => ThemeManager.ThemeChanged -= OnThemeChanged;
    }

    public IReadOnlyList<double> Values
    {
        get => (IReadOnlyList<double>)GetValue(ValuesProperty);
        set => SetValue(ValuesProperty, value);
    }

    public string Unit
    {
        get => (string)GetValue(UnitProperty);
        set => SetValue(UnitProperty, value);
    }

    public string Series
    {
        get => (string)GetValue(SeriesProperty);
        set => SetValue(SeriesProperty, value);
    }

    public bool FillArea
    {
        get => (bool)GetValue(FillAreaProperty);
        set => SetValue(FillAreaProperty, value);
    }

    public bool ShowPoints
    {
        get => (bool)GetValue(ShowPointsProperty);
        set => SetValue(ShowPointsProperty, value);
    }

    public double? Limit
    {
        get => (double?)GetValue(LimitProperty);
        set => SetValue(LimitProperty, value);
    }

    public string LimitLabel
    {
        get => (string)GetValue(LimitLabelProperty);
        set => SetValue(LimitLabelProperty, value);
    }

    public string EmptyText
    {
        get => (string)GetValue(EmptyTextProperty);
        set => SetValue(EmptyTextProperty, value);
    }

    protected override void OnRender(DrawingContext drawingContext)
    {
        ArgumentNullException.ThrowIfNull(drawingContext);
        var dc = drawingContext;
        const double Left = 34;
        // Numbered points carry a label above them, so leave room for it at the top.
        var plotTop = ShowPoints ? 18.0 : 8.0;
        const double Bottom = 6;
        var width = ActualWidth - Left - 8;
        var height = ActualHeight - plotTop - Bottom;
        var values = (Values ?? []).Where(double.IsFinite).ToList();
        var tertiary = Find("Brush.Text.Tertiary");
        if (values.Count < 2 || width <= 0 || height <= 0)
        {
            dc.DrawText(Text(EmptyText, 12, tertiary, mono: false), new Point(Left, plotTop));
            return;
        }

        var line = Find(Series switch { "Series2" => "Brush.Chart.Series2", "Series3" => "Brush.Chart.Series3", _ => "Brush.Accent" });
        var max = Math.Max(Math.Max(values.Max(), Limit ?? double.MinValue), 1);
        var min = Math.Min(0, values.Min());
        var step = NiceStep((max - min) / 4);
        var top = Math.Ceiling(max / step) * step;
        var bottom = Math.Floor(min / step) * step;
        double Y(double v) => plotTop + (height * (top - v) / (top - bottom));

        var grid = new Pen(Find("Brush.Border.Hairline"), 1);
        for (var v = bottom; v <= top + (step / 2); v += step)
        {
            var y = Math.Round(Y(v)) + 0.5;
            dc.DrawLine(grid, new Point(Left, y), new Point(ActualWidth, y));
            var label = Text(v.ToString("0.##", CultureInfo.InvariantCulture), 10, tertiary, mono: true);
            dc.DrawText(label, new Point(Left - 6 - label.Width, y - (label.Height / 2)));
        }

        var points = values.Select((v, i) => new Point(Left + (width * i / (values.Count - 1)), Y(v))).ToList();
        if (FillArea)
        {
            var area = new StreamGeometry();
            using (var g = area.Open())
            {
                g.BeginFigure(new Point(points[0].X, Y(bottom)), true, true);
                g.PolyLineTo(points, true, false);
                g.LineTo(new Point(points[^1].X, Y(bottom)), true, false);
            }

            area.Freeze();
            dc.PushOpacity(0.16);
            dc.DrawGeometry(line, null, area);
            dc.Pop();
        }

        var path = new StreamGeometry();
        using (var g = path.Open())
        {
            g.BeginFigure(points[0], false, false);
            g.PolyLineTo([.. points.Skip(1)], true, true);
        }

        path.Freeze();
        dc.DrawGeometry(null, new Pen(line, 1.5) { LineJoin = PenLineJoin.Round }, path);

        if (Limit is { } limit)
        {
            var caution = Find("Brush.Status.Caution.Fill");
            var y = Y(limit);
            dc.DrawLine(new Pen(caution, 1.2) { DashStyle = new DashStyle([4 / 1.2, 3 / 1.2], 0) }, new Point(Left, y), new Point(ActualWidth, y));
            if (!string.IsNullOrEmpty(LimitLabel))
            {
                var text = Text(LimitLabel, 10, Find("Brush.Status.Caution.Text"), mono: true);
                dc.DrawText(text, new Point(ActualWidth - text.Width - 8, y - text.Height - 1));
            }
        }

        if (ShowPoints)
        {
            var halo = Find("Brush.Bg.Panel");
            var primary = Find("Brush.Text.Primary");
            for (var i = 0; i < points.Count; i++)
            {
                dc.DrawEllipse(halo, new Pen(line, 1.5), points[i], 3.5, 3.5);
                var label = Text((i + 1).ToString(CultureInfo.InvariantCulture), 10, primary, mono: true);
                dc.DrawText(label, new Point(points[i].X - (label.Width / 2), points[i].Y - label.Height - 3));
            }
        }
    }

    private static double NiceStep(double raw)
    {
        var magnitude = Math.Pow(10, Math.Floor(Math.Log10(Math.Max(raw, 1e-6))));
        var leading = raw / magnitude;
        return (leading > 5 ? 10 : leading > 2 ? 5 : leading > 1 ? 2 : 1) * magnitude;
    }

    private Brush Find(string key) => TryFindResource(key) as Brush ?? Brushes.Gray;

    private FormattedText Text(string text, double size, Brush brush, bool mono)
    {
        var family = (FontFamily?)TryFindResource(mono ? "Font.Mono" : "Font.Sans") ?? new FontFamily(mono ? "Consolas" : "Segoe UI");
        return new(text, CultureInfo.CurrentCulture, FlowDirection.LeftToRight, new Typeface(family, FontStyles.Normal, FontWeights.Normal, FontStretches.Normal), size, brush, VisualTreeHelper.GetDpi(this).PixelsPerDip);
    }

    private void OnThemeChanged(object? sender, EventArgs e) => InvalidateVisual();
}

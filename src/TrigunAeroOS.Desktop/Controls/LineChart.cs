using System.Globalization;
using System.Windows;
using System.Windows.Media;

namespace TrigunAeroOS.Desktop.Controls;

/// <summary>A minimal line chart with a filled area and a y-axis, for the altitude history.</summary>
public sealed class LineChart : FrameworkElement
{
    public static readonly DependencyProperty ValuesProperty = DependencyProperty.Register(
        nameof(Values), typeof(IReadOnlyList<double>), typeof(LineChart), new FrameworkPropertyMetadata(Array.Empty<double>(), FrameworkPropertyMetadataOptions.AffectsRender));

    public static readonly DependencyProperty UnitProperty = DependencyProperty.Register(
        nameof(Unit), typeof(string), typeof(LineChart), new FrameworkPropertyMetadata("m", FrameworkPropertyMetadataOptions.AffectsRender));

    private static readonly Pen LinePen = CreatePen();
    private static readonly Brush AreaBrush = CreateArea();
    private static readonly Pen AxisPen = new(Brushes.LightGray, 1);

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

    protected override void OnRender(DrawingContext drawingContext)
    {
        ArgumentNullException.ThrowIfNull(drawingContext);
        const double Left = 44;
        const double Bottom = 8;
        var width = ActualWidth - Left;
        var height = ActualHeight - Bottom;
        var values = Values ?? [];
        var dpi = VisualTreeHelper.GetDpi(this).PixelsPerDip;
        if (values.Count < 2 || width <= 0 || height <= 0)
        {
            drawingContext.DrawText(new FormattedText("No data yet", CultureInfo.CurrentCulture, FlowDirection.LeftToRight, new Typeface("Segoe UI"), 12, Brushes.Gray, dpi), new Point(Left, 8));
            return;
        }

        var max = Math.Max(values.Max(), 1);
        var top = Math.Ceiling(max / 50) * 50;
        for (var i = 0; i <= 4; i++)
        {
            var y = height - (height * i / 4);
            drawingContext.DrawLine(AxisPen, new Point(Left, y), new Point(ActualWidth, y));
            var label = (top * i / 4).ToString("0", CultureInfo.CurrentCulture) + " " + Unit;
            drawingContext.DrawText(new FormattedText(label, CultureInfo.CurrentCulture, FlowDirection.LeftToRight, new Typeface("Segoe UI"), 10, Brushes.Gray, dpi), new Point(0, y - 7));
        }

        var points = values.Select((v, i) => new Point(Left + (width * i / (values.Count - 1)), height - (height * Math.Max(0, v) / top))).ToList();
        var area = new StreamGeometry();
        using (var g = area.Open())
        {
            g.BeginFigure(new Point(points[0].X, height), true, true);
            g.PolyLineTo(points, true, false);
            g.LineTo(new Point(points[^1].X, height), true, false);
        }

        area.Freeze();
        drawingContext.DrawGeometry(AreaBrush, null, area);
        for (var i = 1; i < points.Count; i++)
        {
            drawingContext.DrawLine(LinePen, points[i - 1], points[i]);
        }
    }

    private static Pen CreatePen()
    {
        var pen = new Pen(new SolidColorBrush(Color.FromRgb(0x7C, 0x3A, 0xED)), 2);
        pen.Freeze();
        return pen;
    }

    private static LinearGradientBrush CreateArea()
    {
        var brush = new LinearGradientBrush(Color.FromArgb(0x66, 0x7C, 0x3A, 0xED), Color.FromArgb(0x08, 0x7C, 0x3A, 0xED), 90);
        brush.Freeze();
        return brush;
    }
}

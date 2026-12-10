using System.Windows;
using System.Windows.Media;

namespace TrigunAeroOS.Desktop.Controls;

/// <summary>A 270° arc showing a value against a maximum. With no value, only the track is drawn.</summary>
public sealed class ArcGauge : FrameworkElement
{
    public static readonly DependencyProperty ValueProperty = DependencyProperty.Register(
        nameof(Value), typeof(double?), typeof(ArcGauge), new FrameworkPropertyMetadata(null, FrameworkPropertyMetadataOptions.AffectsRender));

    public static readonly DependencyProperty MaximumProperty = DependencyProperty.Register(
        nameof(Maximum), typeof(double), typeof(ArcGauge), new FrameworkPropertyMetadata(100.0, FrameworkPropertyMetadataOptions.AffectsRender));

    public static readonly DependencyProperty ArcBrushProperty = DependencyProperty.Register(
        nameof(ArcBrush), typeof(Brush), typeof(ArcGauge), new FrameworkPropertyMetadata(Brushes.MediumPurple, FrameworkPropertyMetadataOptions.AffectsRender));

    public double? Value
    {
        get => (double?)GetValue(ValueProperty);
        set => SetValue(ValueProperty, value);
    }

    public double Maximum
    {
        get => (double)GetValue(MaximumProperty);
        set => SetValue(MaximumProperty, value);
    }

    public Brush ArcBrush
    {
        get => (Brush)GetValue(ArcBrushProperty);
        set => SetValue(ArcBrushProperty, value);
    }

    protected override void OnRender(DrawingContext drawingContext)
    {
        ArgumentNullException.ThrowIfNull(drawingContext);
        var radius = (Math.Min(ActualWidth, ActualHeight) / 2) - 6;
        if (radius <= 0)
        {
            return;
        }

        var center = new Point(ActualWidth / 2, ActualHeight / 2);
        DrawArc(drawingContext, center, radius, 135, 270, new Pen(new SolidColorBrush(Color.FromRgb(0xE5, 0xE7, 0xEB)), 8) { StartLineCap = PenLineCap.Round, EndLineCap = PenLineCap.Round });
        if (Value is { } v && double.IsFinite(v) && Maximum > 0)
        {
            var sweep = 270 * Math.Clamp(v / Maximum, 0, 1);
            if (sweep > 0.5)
            {
                DrawArc(drawingContext, center, radius, 135, sweep, new Pen(ArcBrush, 8) { StartLineCap = PenLineCap.Round, EndLineCap = PenLineCap.Round });
            }
        }
    }

    private static void DrawArc(DrawingContext dc, Point center, double radius, double startDegrees, double sweepDegrees, Pen pen)
    {
        static Point On(Point c, double r, double degrees) =>
            new(c.X + (r * Math.Cos(degrees * Math.PI / 180)), c.Y + (r * Math.Sin(degrees * Math.PI / 180)));

        var geometry = new StreamGeometry();
        using (var g = geometry.Open())
        {
            g.BeginFigure(On(center, radius, startDegrees), false, false);
            g.ArcTo(On(center, radius, startDegrees + sweepDegrees), new Size(radius, radius), 0, sweepDegrees > 180, SweepDirection.Clockwise, true, false);
        }

        geometry.Freeze();
        dc.DrawGeometry(null, pen, geometry);
    }
}

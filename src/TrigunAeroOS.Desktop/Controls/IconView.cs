using System.Windows;
using System.Windows.Documents;
using System.Windows.Media;

namespace TrigunAeroOS.Desktop.Controls;

/// <summary>
/// Draws one line icon from Themes/Icons.xaml the way the design does: a 24 × 24 grid scaled to
/// the element's size, stroked at 1.5 grid units with round caps and joins, in the inherited text
/// colour. Decorative: icons sit beside a text label or on a button with an accessible name.
/// </summary>
public sealed class IconView : FrameworkElement
{
    public static readonly DependencyProperty IconProperty = DependencyProperty.Register(
        nameof(Icon), typeof(Geometry), typeof(IconView), new FrameworkPropertyMetadata(null, FrameworkPropertyMetadataOptions.AffectsRender));

    public static readonly DependencyProperty ForegroundProperty = TextElement.ForegroundProperty.AddOwner(
        typeof(IconView), new FrameworkPropertyMetadata(Brushes.Gray, FrameworkPropertyMetadataOptions.Inherits | FrameworkPropertyMetadataOptions.AffectsRender));

    public static readonly DependencyProperty IsDashedProperty = DependencyProperty.Register(
        nameof(IsDashed), typeof(bool), typeof(IconView), new FrameworkPropertyMetadata(false, FrameworkPropertyMetadataOptions.AffectsRender));

    public static readonly DependencyProperty IsFilledProperty = DependencyProperty.Register(
        nameof(IsFilled), typeof(bool), typeof(IconView), new FrameworkPropertyMetadata(false, FrameworkPropertyMetadataOptions.AffectsRender));

    public IconView()
    {
        Width = 17;
        Height = 17;
        SnapsToDevicePixels = false;
        Focusable = false;
        IsHitTestVisible = false;
    }

    public Geometry? Icon
    {
        get => (Geometry?)GetValue(IconProperty);
        set => SetValue(IconProperty, value);
    }

    public Brush Foreground
    {
        get => (Brush)GetValue(ForegroundProperty);
        set => SetValue(ForegroundProperty, value);
    }

    /// <summary>Draws the stroke as 3-on, 2-off dashes (geofence and circle tools).</summary>
    public bool IsDashed
    {
        get => (bool)GetValue(IsDashedProperty);
        set => SetValue(IsDashedProperty, value);
    }

    /// <summary>Fills the shape as well as stroking it (the vehicle arrow, the record dot).</summary>
    public bool IsFilled
    {
        get => (bool)GetValue(IsFilledProperty);
        set => SetValue(IsFilledProperty, value);
    }

    protected override void OnRender(DrawingContext drawingContext)
    {
        ArgumentNullException.ThrowIfNull(drawingContext);
        if (Icon is not { } icon || ActualWidth <= 0 || ActualHeight <= 0)
        {
            return;
        }

        var scale = Math.Min(ActualWidth, ActualHeight) / 24;
        var pen = new Pen(Foreground, 1.5)
        {
            StartLineCap = PenLineCap.Round,
            EndLineCap = PenLineCap.Round,
            DashCap = PenLineCap.Round,
            LineJoin = PenLineJoin.Round,
        };
        if (IsDashed)
        {
            pen.DashStyle = new DashStyle([2, 1.3333], 0);
        }

        drawingContext.PushTransform(new TranslateTransform((ActualWidth - (24 * scale)) / 2, (ActualHeight - (24 * scale)) / 2));
        drawingContext.PushTransform(new ScaleTransform(scale, scale));
        drawingContext.DrawGeometry(IsFilled ? Foreground : null, pen, icon);
        drawingContext.Pop();
        drawingContext.Pop();
    }
}

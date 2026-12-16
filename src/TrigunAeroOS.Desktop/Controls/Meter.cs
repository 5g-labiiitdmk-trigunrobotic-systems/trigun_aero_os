using System.Windows;
using System.Windows.Media;
using TrigunAeroOS.Desktop.Presentation;
using TrigunAeroOS.Desktop.Themes;

namespace TrigunAeroOS.Desktop.Controls;

/// <summary>
/// A thin level bar (battery, link) filled to <see cref="Fraction"/> in the status colour of the
/// inherited <see cref="ToneAssist"/> tone, or the accent colour for neutral values. Always shown
/// beside the number it draws, never on its own.
/// </summary>
public sealed class Meter : FrameworkElement
{
    public static readonly DependencyProperty FractionProperty = DependencyProperty.Register(
        nameof(Fraction), typeof(double), typeof(Meter), new FrameworkPropertyMetadata(0.0, FrameworkPropertyMetadataOptions.AffectsRender));

    public Meter()
    {
        Loaded += (_, _) => ThemeManager.ThemeChanged += OnThemeChanged;
        Unloaded += (_, _) => ThemeManager.ThemeChanged -= OnThemeChanged;
    }

    public double Fraction
    {
        get => (double)GetValue(FractionProperty);
        set => SetValue(FractionProperty, value);
    }

    protected override void OnPropertyChanged(DependencyPropertyChangedEventArgs e)
    {
        base.OnPropertyChanged(e);
        if (e.Property == ToneAssist.ToneProperty)
        {
            InvalidateVisual();
        }
    }

    protected override void OnRender(DrawingContext drawingContext)
    {
        ArgumentNullException.ThrowIfNull(drawingContext);
        var key = ToneAssist.GetTone(this) switch
        {
            Tone.Good => "Brush.Status.Ok.Fill",
            Tone.Warning => "Brush.Status.Caution.Fill",
            Tone.Bad => "Brush.Status.Critical.Fill",
            _ => "Brush.Accent",
        };
        var brush = TryFindResource(key) as Brush ?? Brushes.Gray;
        var width = ActualWidth * Math.Clamp(double.IsFinite(Fraction) ? Fraction : 0, 0, 1);
        drawingContext.DrawRectangle(brush, null, new Rect(0, 0, width, ActualHeight));
    }

    private void OnThemeChanged(object? sender, EventArgs e) => InvalidateVisual();
}

using System.Windows;
using TrigunAeroOS.Desktop.Presentation;

namespace TrigunAeroOS.Desktop.Themes;

/// <summary>
/// Carries a status <see cref="Tone"/> on any element, so styles can colour it with triggers and
/// DynamicResource brushes. A converter would hand out one brush object and keep it after a theme
/// switch; a trigger re-reads the palette. Usage: <c>t:ToneAssist.Tone="{Binding Tone}"</c> with
/// one of the Tone.* styles in Theme.xaml.
/// </summary>
public static class ToneAssist
{
    public static readonly DependencyProperty ToneProperty = DependencyProperty.RegisterAttached(
        "Tone", typeof(Tone), typeof(ToneAssist), new FrameworkPropertyMetadata(Tone.Neutral, FrameworkPropertyMetadataOptions.Inherits));

    public static Tone GetTone(DependencyObject element)
    {
        ArgumentNullException.ThrowIfNull(element);
        return (Tone)element.GetValue(ToneProperty);
    }

    public static void SetTone(DependencyObject element, Tone value)
    {
        ArgumentNullException.ThrowIfNull(element);
        element.SetValue(ToneProperty, value);
    }
}

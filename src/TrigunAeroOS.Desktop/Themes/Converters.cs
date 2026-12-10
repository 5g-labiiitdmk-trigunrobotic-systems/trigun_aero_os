using System.Globalization;
using System.Windows;
using System.Windows.Data;
using System.Windows.Media;
using TrigunAeroOS.Desktop.Presentation;

namespace TrigunAeroOS.Desktop.Themes;

/// <summary>Maps a <see cref="Tone"/> (or its name, such as "Good") to the strong colour brush.</summary>
public sealed class ToneToBrushConverter : IValueConverter
{
    public object Convert(object? value, Type targetType, object? parameter, CultureInfo culture) =>
        Lookup(value, soft: false);

    public object ConvertBack(object? value, Type targetType, object? parameter, CultureInfo culture) =>
        throw new NotSupportedException();

    internal static Brush Lookup(object? value, bool soft)
    {
        var name = value?.ToString() switch
        {
            nameof(Tone.Good) => "Good",
            nameof(Tone.Warning) => "Warning",
            nameof(Tone.Bad) => "Bad",
            "Info" => "Info",
            "Accent" => "Accent",
            _ => soft ? "Neutral" : "MutedText",
        };
        var key = name + (soft ? "SoftBrush" : "Brush");
        return System.Windows.Application.Current?.TryFindResource(key) as Brush ?? Brushes.Gray;
    }
}

/// <summary>Maps a <see cref="Tone"/> to the pale background brush of the same colour.</summary>
public sealed class ToneToSoftBrushConverter : IValueConverter
{
    public object Convert(object? value, Type targetType, object? parameter, CultureInfo culture) =>
        ToneToBrushConverter.Lookup(value, soft: true);

    public object ConvertBack(object? value, Type targetType, object? parameter, CultureInfo culture) =>
        throw new NotSupportedException();
}

/// <summary>Visible when the value is not null (or the reverse with <see cref="Invert"/>).</summary>
public sealed class NullToVisibilityConverter : IValueConverter
{
    public bool Invert { get; set; }

    public object Convert(object? value, Type targetType, object? parameter, CultureInfo culture) =>
        (value is null) ^ Invert ? Visibility.Collapsed : Visibility.Visible;

    public object ConvertBack(object? value, Type targetType, object? parameter, CultureInfo culture) =>
        throw new NotSupportedException();
}

/// <summary>Collapsed when true, visible when false.</summary>
public sealed class InverseBooleanToVisibilityConverter : IValueConverter
{
    public object Convert(object? value, Type targetType, object? parameter, CultureInfo culture) =>
        value is true ? Visibility.Collapsed : Visibility.Visible;

    public object ConvertBack(object? value, Type targetType, object? parameter, CultureInfo culture) =>
        throw new NotSupportedException();
}

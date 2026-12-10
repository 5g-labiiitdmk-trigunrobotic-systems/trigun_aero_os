using System.Globalization;

namespace TrigunAeroOS.Desktop.ViewModels.Pages;

/// <summary>Parses numbers typed on screen, accepting either the current culture or a '.' decimal point.</summary>
internal static class Input
{
    public static bool TryNumber(string? text, out double value)
    {
        value = 0;
        if (string.IsNullOrWhiteSpace(text))
        {
            return false;
        }

        return (double.TryParse(text, NumberStyles.Float, CultureInfo.CurrentCulture, out value)
                || double.TryParse(text, NumberStyles.Float, CultureInfo.InvariantCulture, out value))
            && double.IsFinite(value);
    }

    /// <summary>Empty means "not set"; anything else must be a number.</summary>
    public static bool TryOptionalNumber(string? text, out double? value)
    {
        value = null;
        if (string.IsNullOrWhiteSpace(text))
        {
            return true;
        }

        if (TryNumber(text, out var v))
        {
            value = v;
            return true;
        }

        return false;
    }
}

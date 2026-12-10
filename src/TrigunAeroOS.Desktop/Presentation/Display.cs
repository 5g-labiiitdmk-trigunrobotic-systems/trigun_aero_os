using System.Globalization;

namespace TrigunAeroOS.Desktop.Presentation;

/// <summary>
/// Formats values for display. A missing value is always shown as a dash, never as zero, so the
/// screen never suggests data the vehicle did not send (blueprint 7.3).
/// </summary>
public static class Display
{
    public const string Missing = "—";

    public static string Number(double? value, string unit, int decimals = 1) =>
        value is { } v && double.IsFinite(v)
            ? v.ToString("F" + decimals.ToString(CultureInfo.InvariantCulture), CultureInfo.CurrentCulture) + (unit.Length == 0 ? string.Empty : " " + unit)
            : Missing;

    public static string Latitude(double? value) =>
        value is { } v ? Math.Abs(v).ToString("F5", CultureInfo.CurrentCulture) + "° " + (v >= 0 ? "N" : "S") : Missing;

    public static string Longitude(double? value) =>
        value is { } v ? Math.Abs(v).ToString("F5", CultureInfo.CurrentCulture) + "° " + (v >= 0 ? "E" : "W") : Missing;

    public static string Bytes(long? bytes)
    {
        if (bytes is not { } b || b < 0)
        {
            return Missing;
        }

        string[] units = ["B", "KB", "MB", "GB", "TB"];
        double value = b;
        var unit = 0;
        while (value >= 1024 && unit < units.Length - 1)
        {
            value /= 1024;
            unit++;
        }

        return value.ToString(unit == 0 ? "F0" : "F1", CultureInfo.CurrentCulture) + " " + units[unit];
    }

    public static string Duration(TimeSpan? duration) =>
        duration is { } d && d >= TimeSpan.Zero
            ? ((int)d.TotalHours).ToString("00", CultureInfo.InvariantCulture) + d.ToString(@"\:mm\:ss", CultureInfo.InvariantCulture)
            : Missing;

    public static string LocalTime(DateTimeOffset? utc) =>
        utc is { } t ? t.ToLocalTime().ToString("yyyy-MM-dd HH:mm:ss", CultureInfo.CurrentCulture) : Missing;

    /// <summary>Great-circle distance in metres (haversine), for "distance from home".</summary>
    public static double DistanceMeters(double lat1, double lon1, double lat2, double lon2)
    {
        const double EarthRadius = 6_371_008.8;
        static double Rad(double d) => d * Math.PI / 180;
        var dLat = Rad(lat2 - lat1);
        var dLon = Rad(lon2 - lon1);
        var a = (Math.Sin(dLat / 2) * Math.Sin(dLat / 2)) + (Math.Cos(Rad(lat1)) * Math.Cos(Rad(lat2)) * Math.Sin(dLon / 2) * Math.Sin(dLon / 2));
        return 2 * EarthRadius * Math.Asin(Math.Min(1, Math.Sqrt(a)));
    }
}

/// <summary>How a status line should look.</summary>
public enum Tone
{
    Neutral,
    Good,
    Warning,
    Bad,
}

/// <summary>One line in a status list, such as "GPS — Good".</summary>
public sealed record StatusItem(string Label, string Value, Tone Tone);

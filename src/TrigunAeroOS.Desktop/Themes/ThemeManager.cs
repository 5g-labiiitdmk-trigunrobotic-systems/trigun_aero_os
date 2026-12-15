using System.Windows;
using Microsoft.Win32;

namespace TrigunAeroOS.Desktop.Themes;

/// <summary>The theme the person picked in Settings: a fixed palette, or whatever Windows uses.</summary>
public enum ThemeChoice
{
    Dark,
    Light,
    System,
}

/// <summary>
/// Switches between the dark (default) and light palettes of the owner's design of 2026-12-15.
/// Both palettes hold the same brush keys; the active one is the merged dictionary whose source
/// ends in <c>Palette.Dark.xaml</c> or <c>Palette.Light.xaml</c>, and it is replaced in place,
/// so every <c>DynamicResource</c> follows. Hand-drawn controls (map, charts, attitude
/// indicator) listen to <see cref="ThemeChanged"/> and redraw.
/// </summary>
public static class ThemeManager
{
    private const string DarkSource = "Themes/Palette.Dark.xaml";
    private const string LightSource = "Themes/Palette.Light.xaml";
    private static bool _listening;

    /// <summary>Raised on the UI thread after the palette changed.</summary>
    public static event EventHandler? ThemeChanged;

    public static ThemeChoice Choice { get; private set; } = ThemeChoice.Dark;

    /// <summary>True while the light palette is showing.</summary>
    public static bool IsLight { get; private set; }

    /// <summary>Reads a stored choice ("Dark", "Light", "System"); anything else is the default, dark.</summary>
    public static ThemeChoice Parse(string? stored) =>
        Enum.TryParse<ThemeChoice>(stored, ignoreCase: true, out var choice) && Enum.IsDefined(choice) ? choice : ThemeChoice.Dark;

    /// <summary>Shows the palette for <paramref name="choice"/>. Safe to call again with the same choice.</summary>
    public static void Apply(ThemeChoice choice)
    {
        Choice = choice;
        if (choice == ThemeChoice.System && !_listening)
        {
            SystemEvents.UserPreferenceChanged += OnSystemPreferenceChanged;
            _listening = true;
        }
        else if (choice != ThemeChoice.System && _listening)
        {
            SystemEvents.UserPreferenceChanged -= OnSystemPreferenceChanged;
            _listening = false;
        }

        Show(choice switch
        {
            ThemeChoice.Light => true,
            ThemeChoice.System => WindowsUsesLightTheme(),
            _ => false,
        });
    }

    private static void Show(bool light)
    {
        var resources = System.Windows.Application.Current?.Resources;
        if (resources is null)
        {
            return;
        }

        var dictionaries = resources.MergedDictionaries;
        var index = FindPalette(dictionaries);
        if (index >= 0 && IsLight == light && dictionaries[index].Source?.OriginalString.EndsWith(light ? LightSource : DarkSource, StringComparison.OrdinalIgnoreCase) == true)
        {
            return;
        }

        var palette = new ResourceDictionary { Source = new Uri("pack://application:,,,/TrigunAeroOS;component/" + (light ? LightSource : DarkSource), UriKind.Absolute) };
        if (index >= 0)
        {
            dictionaries[index] = palette;
        }
        else
        {
            dictionaries.Insert(0, palette);
        }

        IsLight = light;
        ThemeChanged?.Invoke(null, EventArgs.Empty);
    }

    /// <summary>The merged dictionary holding the palette, found anywhere in the application's resource tree.</summary>
    private static int FindPalette(System.Collections.ObjectModel.Collection<ResourceDictionary> dictionaries)
    {
        for (var i = 0; i < dictionaries.Count; i++)
        {
            var source = dictionaries[i].Source?.OriginalString ?? string.Empty;
            if (source.EndsWith("Palette.Dark.xaml", StringComparison.OrdinalIgnoreCase) || source.EndsWith("Palette.Light.xaml", StringComparison.OrdinalIgnoreCase))
            {
                return i;
            }
        }

        return -1;
    }

    /// <summary>Windows' "app mode" setting. Unreadable (or not Windows 10+) means dark, the design's default.</summary>
    private static bool WindowsUsesLightTheme()
    {
        try
        {
            using var key = Registry.CurrentUser.OpenSubKey(@"Software\Microsoft\Windows\CurrentVersion\Themes\Personalize");
            return key?.GetValue("AppsUseLightTheme") is int value && value != 0;
        }
        catch (System.Security.SecurityException)
        {
            return false;
        }
    }

    private static void OnSystemPreferenceChanged(object? sender, UserPreferenceChangedEventArgs e)
    {
        if (e.Category is UserPreferenceCategory.General or UserPreferenceCategory.Color or UserPreferenceCategory.VisualStyle)
        {
            System.Windows.Application.Current?.Dispatcher.BeginInvoke(() => Apply(ThemeChoice.System));
        }
    }
}

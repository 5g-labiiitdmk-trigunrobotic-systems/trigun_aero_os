using System.Text.RegularExpressions;

namespace TrigunAeroOS.Architecture.Tests;

/// <summary>
/// Source checks on the Windows-only Desktop project, so they also run on Linux and macOS.
/// Phase 6 acceptance: screens never reach the database, files or hardware directly (ADR-0002),
/// and every resource a screen asks for exists (a missing one is a crash at run time).
/// </summary>
public sealed partial class DesktopSourceTests
{
    private static readonly string DesktopDirectory = Path.Combine(FindRepositoryRoot(), "src", "TrigunAeroOS.Desktop");

    [Fact]
    public void Only_the_composition_root_uses_infrastructure_or_sqlite()
    {
        var offenders = SourceFiles("*.cs")
            .Concat(SourceFiles("*.xaml"))
            .Where(f => !f.Contains(Path.DirectorySeparatorChar + "Composition" + Path.DirectorySeparatorChar, StringComparison.Ordinal))
            .Where(f =>
            {
                var text = File.ReadAllText(f);
                return text.Contains("TrigunAeroOS.Infrastructure", StringComparison.Ordinal)
                    || text.Contains("Microsoft.Data.Sqlite", StringComparison.Ordinal)
                    || text.Contains("System.IO.Ports", StringComparison.Ordinal);
            })
            .Select(f => Path.GetRelativePath(DesktopDirectory, f))
            .ToList();

        Assert.Empty(offenders);
    }

    [Fact]
    public void Every_static_resource_used_in_xaml_is_defined()
    {
        var files = SourceFiles("*.xaml").ToList();
        Assert.NotEmpty(files);
        var text = files.ToDictionary(f => f, File.ReadAllText);

        var defined = text.Values.SelectMany(t => KeyPattern().Matches(t).Select(m => m.Groups[1].Value)).ToHashSet(StringComparer.Ordinal);
        var missing = text
            .SelectMany(pair => UsePattern().Matches(pair.Value)
                .Select(m => m.Groups[1].Value)
                .Where(key => !key.StartsWith('{') && !defined.Contains(key))
                .Select(key => Path.GetFileName(pair.Key) + ": " + key))
            .Distinct(StringComparer.Ordinal)
            .ToList();

        Assert.Empty(missing);
    }

    [Fact]
    public void Flight_control_buttons_fly_the_simulator_only()
    {
        // The owner chose "Buttons plus a gamepad" (2026-12-17, ADR-0017): the strip's buttons fly
        // the built-in simulator. Real vehicles stay receive-only until the flight-command safety
        // specification is approved, so every strip button must go through the one simulator
        // command, and no screen may reach a transport or name a vehicle command of its own.
        var templates = File.ReadAllText(Path.Combine(DesktopDirectory, "Views", "PageTemplates.xaml"));
        var controlButtons = ControlButtonPattern().Matches(templates);
        Assert.Equal(2, controlButtons.Count); // the five-button row's template and ABORT
        Assert.All(controlButtons, m => Assert.Contains("RunSimulatorControlCommand", m.Value, StringComparison.Ordinal));
        Assert.All(controlButtons, m => Assert.DoesNotContain("IsEnabled=\"True\"", m.Value, StringComparison.Ordinal));

        var viewModels = Directory.EnumerateFiles(Path.Combine(DesktopDirectory, "ViewModels"), "*.cs", SearchOption.AllDirectories)
            .Select(File.ReadAllText)
            .ToList();
        Assert.DoesNotContain(viewModels, t => CommandWordPattern().IsMatch(t));
        Assert.DoesNotContain(viewModels, t => t.Contains("ITelemetryTransport", StringComparison.Ordinal) || t.Contains("ITelemetryChannelFactory", StringComparison.Ordinal));
        var commandCallers = viewModels.Where(t => t.Contains("SimulatorControl.ExecuteAsync", StringComparison.Ordinal)).ToList();
        Assert.Single(commandCallers); // Mission Control's strip; the gamepad goes through GamepadSimulatorControl
    }

    [Fact]
    public void Dark_and_light_palettes_define_the_same_brushes()
    {
        // ThemeManager swaps one palette for the other at run time (ADR-0014). A brush that only
        // one palette defines would vanish, or keep the old colour, when the theme changes.
        var themes = Path.Combine(DesktopDirectory, "Themes");
        var dark = PaletteKeys(Path.Combine(themes, "Palette.Dark.xaml"));
        var light = PaletteKeys(Path.Combine(themes, "Palette.Light.xaml"));

        Assert.NotEmpty(dark);
        Assert.Equal(dark.Order(StringComparer.Ordinal), light.Order(StringComparer.Ordinal));
    }

    [Fact]
    public void Palette_brushes_are_read_as_dynamic_resources()
    {
        // A StaticResource lookup is resolved once, so that element would keep the first theme's
        // colour after the owner switches between dark and light.
        var offenders = SourceFiles("*.xaml")
            .SelectMany(f => StaticBrushPattern().Matches(File.ReadAllText(f)).Select(m => Path.GetFileName(f) + ": " + m.Value))
            .Distinct(StringComparer.Ordinal)
            .ToList();

        Assert.Empty(offenders);
    }

    private static List<string> PaletteKeys(string path) =>
        KeyPattern().Matches(File.ReadAllText(path)).Select(m => m.Groups[1].Value).ToList();

    private static IEnumerable<string> SourceFiles(string pattern) =>
        Directory.EnumerateFiles(DesktopDirectory, pattern, SearchOption.AllDirectories)
            .Where(f => !f.Contains(Path.DirectorySeparatorChar + "obj" + Path.DirectorySeparatorChar, StringComparison.Ordinal)
                     && !f.Contains(Path.DirectorySeparatorChar + "bin" + Path.DirectorySeparatorChar, StringComparison.Ordinal));

    private static string FindRepositoryRoot()
    {
        var directory = new DirectoryInfo(AppContext.BaseDirectory);
        while (directory is not null && !File.Exists(Path.Combine(directory.FullName, "TrigunAeroOS.sln")))
        {
            directory = directory.Parent;
        }

        return directory?.FullName ?? throw new InvalidOperationException("Could not find TrigunAeroOS.sln above the test output folder.");
    }

    [GeneratedRegex("x:Key=\"([^\"]+)\"")]
    private static partial Regex KeyPattern();

    [GeneratedRegex(@"\{StaticResource\s+([^}\s]+)\s*\}")]
    private static partial Regex UsePattern();

    [GeneratedRegex(@"\{StaticResource\s+Brush\.[^}]*\}")]
    private static partial Regex StaticBrushPattern();

    /// <summary>The flight-control strip's buttons (each carries the simulator command).</summary>
    [GeneratedRegex("<Button[^>]*Button\\.Strip\\.Control[^>]*>")]
    private static partial Regex ControlButtonPattern();

    /// <summary>Method names that would mean a vehicle command had been wired up.</summary>
    [GeneratedRegex(@"\b(Arm|Disarm|Takeoff|TakeOff|Land|ReturnToLaunch|Rtl|SetMode|Abort)(Async)?\s*\(")]
    private static partial Regex CommandWordPattern();
}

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
    public void Flight_control_buttons_stay_disabled_until_the_safety_specification_is_approved()
    {
        // The owner chose to make these controls work, but only after an approved safety
        // specification and a chosen autopilot protocol (CLAUDE_LOG entry 7). Until then nothing
        // on screen may be wired to a command.
        var templates = File.ReadAllText(Path.Combine(DesktopDirectory, "Views", "PageTemplates.xaml"));
        var controlButtons = ControlButtonPattern().Matches(templates);
        Assert.NotEmpty(controlButtons);
        Assert.All(controlButtons, m => Assert.Contains("IsEnabled=\"False\"", m.Value, StringComparison.Ordinal));

        var viewModels = Directory.EnumerateFiles(Path.Combine(DesktopDirectory, "ViewModels"), "*.cs", SearchOption.AllDirectories)
            .Select(File.ReadAllText);
        Assert.DoesNotContain(viewModels, t => CommandWordPattern().IsMatch(t));
    }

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

    /// <summary>Buttons in the mockup's quick actions and mission bar.</summary>
    [GeneratedRegex("<Button[^>]*ControlsNotice[^>]*>")]
    private static partial Regex ControlButtonPattern();

    /// <summary>Method names that would mean a vehicle command had been wired up.</summary>
    [GeneratedRegex(@"\b(Arm|Disarm|Takeoff|TakeOff|Land|ReturnToLaunch|Rtl|SetMode|Abort)(Async)?\s*\(")]
    private static partial Regex CommandWordPattern();
}

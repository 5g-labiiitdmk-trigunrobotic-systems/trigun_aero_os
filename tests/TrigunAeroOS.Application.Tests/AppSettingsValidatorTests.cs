using TrigunAeroOS.Application.Settings;

namespace TrigunAeroOS.Application.Tests;

public sealed class AppSettingsValidatorTests
{
    private readonly AppSettingsValidator _validator = new();

    [Fact]
    public void Valid_settings_pass()
    {
        var settings = new AppSettings { DatabasePath = "Data/trigun.db" };

        Assert.True(_validator.Validate(null, settings).Succeeded);
    }

    [Theory]
    [InlineData("")]
    [InlineData("   ")]
    public void Missing_database_path_fails(string path)
    {
        var result = _validator.Validate(null, new AppSettings { DatabasePath = path });

        Assert.True(result.Failed);
        Assert.Contains(result.Failures!, f => f.Contains("DatabasePath", StringComparison.Ordinal));
    }

    [Fact]
    public void Path_with_null_character_fails_without_echoing_value()
    {
        const string bad = "secret-looking-value\0.db";

        var result = _validator.Validate(null, new AppSettings { DatabasePath = bad });

        Assert.True(result.Failed);
        Assert.DoesNotContain(result.Failures!, f => f.Contains("secret-looking-value", StringComparison.Ordinal));
    }

    [Fact]
    public void Overlong_path_fails()
    {
        var result = _validator.Validate(null, new AppSettings { DatabasePath = new string('a', 300) });

        Assert.True(result.Failed);
    }

    [Fact]
    public void Enabled_simulator_requires_profile()
    {
        var settings = new AppSettings
        {
            DatabasePath = "Data/trigun.db",
            Simulator = new SimulatorSettings { Enabled = true, Profile = "" },
        };

        var result = _validator.Validate(null, settings);

        Assert.True(result.Failed);
        Assert.Contains(result.Failures!, f => f.Contains("Simulator:Profile", StringComparison.Ordinal));
    }

    [Fact]
    public void Disabled_simulator_does_not_require_profile()
    {
        var settings = new AppSettings { DatabasePath = "Data/trigun.db", Simulator = new SimulatorSettings() };

        Assert.True(_validator.Validate(null, settings).Succeeded);
    }
}

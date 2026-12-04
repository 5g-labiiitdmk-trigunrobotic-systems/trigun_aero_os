using Microsoft.Extensions.Configuration;
using TrigunAeroOS.Application.Settings;
using TrigunAeroOS.Infrastructure.Configuration;

namespace TrigunAeroOS.Infrastructure.Tests;

public sealed class AppConfigurationBuilderTests : IDisposable
{
    private readonly string _settingsDir = Directory.CreateTempSubdirectory("trigun-settings-").FullName;
    private readonly string _workDir = Directory.CreateTempSubdirectory("trigun-work-").FullName;

    public AppConfigurationBuilderTests()
    {
        File.WriteAllText(Path.Combine(_settingsDir, "appsettings.json"),
            """{ "TrigunAeroOS": { "DatabasePath": "from-appsettings.db" } }""");
        File.WriteAllText(Path.Combine(_settingsDir, "appsettings.Development.json"),
            """{ "TrigunAeroOS": { "DatabasePath": "from-dev-appsettings.db" } }""");
    }

    public void Dispose()
    {
        Directory.Delete(_settingsDir, recursive: true);
        Directory.Delete(_workDir, recursive: true);
    }

    [Theory]
    [InlineData(null, AppEnvironment.Production)]
    [InlineData("", AppEnvironment.Production)]
    [InlineData("Staging", AppEnvironment.Production)]
    [InlineData("Production", AppEnvironment.Production)]
    [InlineData("development", AppEnvironment.Development)]
    [InlineData(" Development ", AppEnvironment.Development)]
    public void Unknown_or_missing_environment_means_production(string? value, AppEnvironment expected)
    {
        var vars = new Dictionary<string, string>();
        if (value is not null)
        {
            vars["APP_ENVIRONMENT"] = value;
        }

        Assert.Equal(expected, AppConfigurationBuilder.ResolveEnvironment(vars));
    }

    [Fact]
    public void Production_ignores_development_file_and_dotenv()
    {
        File.WriteAllText(Path.Combine(_workDir, ".env"), "APP_DATABASE_PATH=from-dotenv.db");

        var config = AppConfigurationBuilder.Build(_settingsDir, _workDir, new Dictionary<string, string>(), out var env);

        Assert.Equal(AppEnvironment.Production, env);
        Assert.Equal("from-appsettings.db", config["TrigunAeroOS:DatabasePath"]);
    }

    [Fact]
    public void Dotenv_cannot_switch_to_development()
    {
        File.WriteAllText(Path.Combine(_workDir, ".env"), "APP_ENVIRONMENT=Development\nAPP_DATABASE_PATH=from-dotenv.db");

        var config = AppConfigurationBuilder.Build(_settingsDir, _workDir, new Dictionary<string, string>(), out var env);

        Assert.Equal(AppEnvironment.Production, env);
        Assert.Equal("from-appsettings.db", config["TrigunAeroOS:DatabasePath"]);
    }

    [Fact]
    public void Development_layers_dev_file_then_dotenv_then_process_variables()
    {
        var vars = new Dictionary<string, string> { ["APP_ENVIRONMENT"] = "Development" };

        var devOnly = AppConfigurationBuilder.Build(_settingsDir, _workDir, vars, out _);
        Assert.Equal("from-dev-appsettings.db", devOnly["TrigunAeroOS:DatabasePath"]);

        File.WriteAllText(Path.Combine(_workDir, ".env"), "APP_DATABASE_PATH=from-dotenv.db\nAPP_SIMULATOR_PROFILE=Sample");
        var withDotEnv = AppConfigurationBuilder.Build(_settingsDir, _workDir, vars, out _);
        Assert.Equal("from-dotenv.db", withDotEnv["TrigunAeroOS:DatabasePath"]);
        Assert.Equal("Sample", withDotEnv["TrigunAeroOS:Simulator:Profile"]);

        vars["APP_DATABASE_PATH"] = "from-process.db";
        var withProcess = AppConfigurationBuilder.Build(_settingsDir, _workDir, vars, out _);
        Assert.Equal("from-process.db", withProcess["TrigunAeroOS:DatabasePath"]);
    }

    [Fact]
    public void Unlisted_variables_never_enter_configuration()
    {
        var vars = new Dictionary<string, string>
        {
            ["APP_ENVIRONMENT"] = "Development",
            ["APP_API_TOKEN"] = "do-not-read",
            ["TrigunAeroOS__DatabasePath"] = "do-not-read",
        };

        var config = AppConfigurationBuilder.Build(_settingsDir, _workDir, vars, out _);

        Assert.DoesNotContain(config.AsEnumerable(), kv => kv.Value == "do-not-read");
    }

    [Fact]
    public void Built_in_defaults_apply()
    {
        var config = AppConfigurationBuilder.Build(_settingsDir, _workDir, new Dictionary<string, string>(), out _);

        Assert.Equal("false", config["TrigunAeroOS:Simulator:Enabled"]);
        Assert.Equal("Information", config["Logging:LogLevel:Default"]);
    }

    [Fact]
    public void Missing_appsettings_fails()
    {
        File.Delete(Path.Combine(_settingsDir, "appsettings.json"));

        Assert.Throws<FileNotFoundException>(() =>
            AppConfigurationBuilder.Build(_settingsDir, _workDir, new Dictionary<string, string>(), out _));
    }
}

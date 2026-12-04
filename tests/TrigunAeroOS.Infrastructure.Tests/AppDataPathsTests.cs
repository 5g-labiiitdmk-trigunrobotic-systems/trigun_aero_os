using TrigunAeroOS.Application.Settings;
using TrigunAeroOS.Infrastructure.FileStorage;

namespace TrigunAeroOS.Infrastructure.Tests;

public sealed class AppDataPathsTests
{
    private static readonly string Root = Path.Combine(Path.GetTempPath(), "trigun-paths-root");

    [Fact]
    public void Layout_follows_blueprint_folders()
    {
        var paths = new AppDataPaths(Root, "Data/app.db");

        Assert.Equal(Path.Combine(Path.GetFullPath(Root), "Data", "app.db"), paths.DatabaseFile);
        Assert.Equal(Path.Combine(Path.GetFullPath(Root), "Logs"), paths.Logs);
        Assert.Equal(Path.Combine(Path.GetFullPath(Root), "Backups"), paths.Backups);
    }

    [Theory]
    [InlineData("../outside.db")]
    [InlineData("Data/../../outside.db")]
    public void Database_path_cannot_escape_the_data_root(string relative)
    {
        Assert.Throws<ArgumentException>(() => new AppDataPaths(Root, relative));
    }

    [Fact]
    public void Absolute_database_path_is_rejected()
    {
        Assert.Throws<ArgumentException>(() => new AppDataPaths(Root, Path.Combine(Path.GetTempPath(), "x.db")));
    }

    [Fact]
    public void Development_default_is_data_under_working_directory()
    {
        var work = Path.Combine(Path.GetTempPath(), "trigun-work");
        var paths = AppDataPaths.FromSettings(new AppSettings { DatabasePath = "Data/d.db" }, AppEnvironment.Development, work);

        Assert.Equal(Path.GetFullPath(Path.Combine(work, "data")), paths.Root);
    }

    [Fact]
    public void Production_default_is_machine_wide_program_data()
    {
        var paths = AppDataPaths.FromSettings(new AppSettings { DatabasePath = "Data/d.db" }, AppEnvironment.Production, Path.GetTempPath());

        var expected = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.CommonApplicationData), AppDataPaths.ProductFolderName);
        Assert.Equal(Path.GetFullPath(expected), paths.Root);
    }

    [Fact]
    public void Configured_directory_wins()
    {
        var configured = Path.Combine(Path.GetTempPath(), "trigun-configured");
        var paths = AppDataPaths.FromSettings(new AppSettings { DataDirectory = configured, DatabasePath = "Data/d.db" }, AppEnvironment.Production, "/ignored");

        Assert.Equal(Path.GetFullPath(configured), paths.Root);
    }
}

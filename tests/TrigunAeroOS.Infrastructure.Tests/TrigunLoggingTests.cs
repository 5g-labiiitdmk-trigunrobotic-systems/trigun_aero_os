using Microsoft.Extensions.Configuration;
using Serilog.Events;
using TrigunAeroOS.Infrastructure.FileStorage;
using TrigunAeroOS.Infrastructure.Logging;

namespace TrigunAeroOS.Infrastructure.Tests;

public sealed class TrigunLoggingTests
{
    [Theory]
    [InlineData("Debug", LogEventLevel.Debug)]
    [InlineData("warning", LogEventLevel.Warning)]
    [InlineData("Trace", LogEventLevel.Verbose)]
    [InlineData("nonsense", LogEventLevel.Information)]
    [InlineData(null, LogEventLevel.Information)]
    public void Maps_level_names(string? value, LogEventLevel expected)
    {
        Assert.Equal(expected, TrigunLogging.ParseLevel(value, LogEventLevel.Information));
    }

    [Fact]
    public void Writes_structured_json_lines_with_utc_timestamps_to_the_logs_folder()
    {
        var root = Directory.CreateTempSubdirectory("trigun-log-").FullName;
        try
        {
            var paths = new AppDataPaths(root, "Data/x.db");
            var config = new ConfigurationBuilder().AddInMemoryCollection().Build();

            var logger = TrigunLogging.CreateLogger(paths, config, retentionDays: 7, environmentName: "Development");
            logger.Information("Test event {Count}", 3);
            ((IDisposable)logger).Dispose();

            var file = Assert.Single(Directory.GetFiles(paths.Logs, "trigun-aeroos-*.clef"));
            var line = Assert.Single(File.ReadAllLines(file));
            Assert.Contains("\"Count\":3", line, StringComparison.Ordinal);
            Assert.Contains("\"Environment\":\"Development\"", line, StringComparison.Ordinal);
            Assert.Matches("\"@t\":\"[^\"]+Z\"", line);
        }
        finally
        {
            Directory.Delete(root, recursive: true);
        }
    }
}

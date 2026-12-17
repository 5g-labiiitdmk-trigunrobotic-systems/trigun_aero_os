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

    [Fact]
    public void Properties_that_look_like_secrets_are_masked_even_inside_objects()
    {
        var root = Directory.CreateTempSubdirectory("trigun-log-").FullName;
        try
        {
            var paths = new AppDataPaths(root, "Data/x.db");
            var config = new ConfigurationBuilder().AddInMemoryCollection().Build();

            var logger = TrigunLogging.CreateLogger(paths, config, retentionDays: 7, environmentName: "Development");
            logger.Information("Sign-in {User} {Password} {ApiToken} {@Request}", "pilot", "hunter2-hunter2", "tok-123", new { Name = "x", PasswordHash = "$argon2id$abc", ConnectionString = "Data Source=secret" });
            ((IDisposable)logger).Dispose();

            var line = Assert.Single(File.ReadAllLines(Assert.Single(Directory.GetFiles(paths.Logs, "trigun-aeroos-*.clef"))));
            Assert.Contains("\"User\":\"pilot\"", line, StringComparison.Ordinal);
            Assert.Contains("\"Name\":\"x\"", line, StringComparison.Ordinal);
            foreach (var secret in new[] { "hunter2", "tok-123", "argon2id", "Data Source" })
            {
                Assert.DoesNotContain(secret, line, StringComparison.Ordinal);
            }

            Assert.Contains("\"Password\":\"***\"", line, StringComparison.Ordinal);
        }
        finally
        {
            Directory.Delete(root, recursive: true);
        }
    }

    [Theory]
    [InlineData("Password", true)]
    [InlineData("newPwd", true)]
    [InlineData("ClientSecret", true)]
    [InlineData("access_token", true)]
    [InlineData("PrivateKey", true)]
    [InlineData("PasswordHash", true)]
    [InlineData("SessionId", false)]
    [InlineData("BackupFile", false)]
    [InlineData("Transport", false)]
    public void Recognises_sensitive_property_names(string name, bool sensitive) =>
        Assert.Equal(sensitive, SensitivePropertyMasker.IsSensitive(name));
}

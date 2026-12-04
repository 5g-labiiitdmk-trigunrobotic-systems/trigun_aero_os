using TrigunAeroOS.Infrastructure.Configuration;

namespace TrigunAeroOS.Infrastructure.Tests;

public sealed class DotEnvParserTests
{
    [Fact]
    public void Parses_keys_values_comments_and_quotes()
    {
        const string content = """
            # comment

            APP_LOG_LEVEL=Debug
            APP_DATABASE_PATH = "./data/dev db.db"
            APP_SIMULATOR_PROFILE='Sample # not a comment'
            APP_SIMULATOR_ENABLED=true # trailing comment
            EMPTY_VALUE=
            """;

        var values = DotEnvParser.Parse(content);

        Assert.Equal("Debug", values["APP_LOG_LEVEL"]);
        Assert.Equal("./data/dev db.db", values["APP_DATABASE_PATH"]);
        Assert.Equal("Sample # not a comment", values["APP_SIMULATOR_PROFILE"]);
        Assert.Equal("true", values["APP_SIMULATOR_ENABLED"]);
        Assert.Equal(string.Empty, values["EMPTY_VALUE"]);
    }

    [Fact]
    public void Handles_windows_line_endings()
    {
        var values = DotEnvParser.Parse("A=1\r\nB=2\r\n");

        Assert.Equal("1", values["A"]);
        Assert.Equal("2", values["B"]);
    }

    [Theory]
    [InlineData("NO_EQUALS_SIGN")]
    [InlineData("=value")]
    [InlineData("lower_case=1")]
    [InlineData("BAD-KEY=1")]
    [InlineData("QUOTED=\"unterminated")]
    public void Rejects_malformed_lines(string line)
    {
        Assert.Throws<FormatException>(() => DotEnvParser.Parse(line));
    }

    [Fact]
    public void Rejects_duplicate_keys()
    {
        Assert.Throws<FormatException>(() => DotEnvParser.Parse("A=1\nA=2"));
    }

    [Fact]
    public void Error_messages_never_contain_the_line_content()
    {
        var ex = Assert.Throws<FormatException>(() => DotEnvParser.Parse("ok=SuperSecretValue123"));

        Assert.DoesNotContain("SuperSecretValue123", ex.Message, StringComparison.Ordinal);
        Assert.Contains("line 1", ex.Message, StringComparison.Ordinal);
    }

    [Fact]
    public void Does_not_expand_variables()
    {
        var values = DotEnvParser.Parse("A=$HOME\nB=${A}");

        Assert.Equal("$HOME", values["A"]);
        Assert.Equal("${A}", values["B"]);
    }

    [Fact]
    public void Rejects_oversized_file()
    {
        var path = Path.GetTempFileName();
        try
        {
            File.WriteAllText(path, "A=" + new string('x', DotEnvParser.MaxFileBytes));

            Assert.Throws<FormatException>(() => DotEnvParser.ParseFile(path));
        }
        finally
        {
            File.Delete(path);
        }
    }
}

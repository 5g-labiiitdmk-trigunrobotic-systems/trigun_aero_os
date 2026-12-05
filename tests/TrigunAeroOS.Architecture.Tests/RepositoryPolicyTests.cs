using System.Text.RegularExpressions;

namespace TrigunAeroOS.Architecture.Tests;

/// <summary>Checks the secret-handling rules from blueprint 10.1 and 11.3 against the repository itself.</summary>
public sealed partial class RepositoryPolicyTests
{
    private static readonly string Root = FindRepositoryRoot();

    private static readonly string[] SkippedDirectories = [".git", "bin", "obj", "TestResults", "artifacts", ".vs", "node_modules"];

    [GeneratedRegex(@"-----BEGIN (RSA |EC |OPENSSH |ENCRYPTED |DSA )?PRIVATE KEY-----")]
    private static partial Regex PrivateKeyPattern();

    private static string FindRepositoryRoot()
    {
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        while (dir is not null && !File.Exists(Path.Combine(dir.FullName, "global.json")))
        {
            dir = dir.Parent;
        }

        return dir?.FullName ?? throw new InvalidOperationException("Repository root (global.json) not found.");
    }

    private static IEnumerable<string> RepositoryFiles(string directory)
    {
        foreach (var file in Directory.EnumerateFiles(directory))
        {
            yield return file;
        }

        foreach (var sub in Directory.EnumerateDirectories(directory))
        {
            if (!SkippedDirectories.Contains(Path.GetFileName(sub), StringComparer.OrdinalIgnoreCase))
            {
                foreach (var file in RepositoryFiles(sub))
                {
                    yield return file;
                }
            }
        }
    }

    [Fact]
    public void Gitignore_excludes_env_files_and_private_keys()
    {
        var lines = File.ReadAllLines(Path.Combine(Root, ".gitignore")).Select(l => l.Trim()).ToHashSet(StringComparer.Ordinal);

        Assert.Contains(".env", lines);
        Assert.Contains("!.env.example", lines);
        Assert.Contains("*.pfx", lines);
        Assert.Contains("*.key", lines);
        Assert.Contains("*.pem", lines);
    }

    [Fact]
    public void Env_example_holds_only_documented_non_secret_keys()
    {
        var allowed = new HashSet<string>(StringComparer.Ordinal)
        {
            "APP_LOG_LEVEL", "APP_DATA_DIRECTORY", "APP_DATABASE_PATH", "APP_SIMULATOR_ENABLED", "APP_SIMULATOR_PROFILE",
        };

        var keys = File.ReadAllLines(Path.Combine(Root, ".env.example"))
            .Select(l => l.Trim())
            .Where(l => l.Length > 0 && !l.StartsWith('#'))
            .Select(l => l.Split('=', 2)[0].Trim())
            .ToList();

        Assert.NotEmpty(keys);
        Assert.All(keys, k => Assert.Contains(k, allowed));
    }

    [Fact]
    public void No_private_key_material_in_repository()
    {
        var offenders = RepositoryFiles(Root)
            .Where(f => new FileInfo(f).Length < 1024 * 1024)
            .Where(f => PrivateKeyPattern().IsMatch(File.ReadAllText(f)))
            .Where(f => !f.EndsWith(nameof(RepositoryPolicyTests) + ".cs", StringComparison.Ordinal))
            .ToList();

        Assert.Empty(offenders);
    }
}

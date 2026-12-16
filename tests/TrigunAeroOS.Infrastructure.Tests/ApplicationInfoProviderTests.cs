using System.Reflection;
using TrigunAeroOS.Application.Settings;
using TrigunAeroOS.Infrastructure.Diagnostics;

namespace TrigunAeroOS.Infrastructure.Tests;

public sealed class ApplicationInfoProviderTests
{
    [Fact]
    public void Reports_product_version_environment_and_runtime()
    {
        var provider = new AssemblyApplicationInfoProvider(typeof(AssemblyApplicationInfoProvider).Assembly, AppEnvironment.Development);

        var info = provider.GetApplicationInfo();

        Assert.Equal("Trigun AeroOS", info.ProductName);
        var expected = typeof(AssemblyApplicationInfoProvider).Assembly.GetCustomAttribute<AssemblyInformationalVersionAttribute>()!.InformationalVersion;
        Assert.Equal(expected, info.Version);
        Assert.StartsWith("0.7.0", info.Version, StringComparison.Ordinal);
        Assert.Equal("Development", info.EnvironmentName);
        Assert.Contains(".NET", info.RuntimeVersion, StringComparison.Ordinal);
    }
}

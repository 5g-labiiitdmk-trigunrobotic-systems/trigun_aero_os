using System.Reflection;
using System.Runtime.InteropServices;
using TrigunAeroOS.Application.Diagnostics;
using TrigunAeroOS.Application.Settings;
using TrigunAeroOS.Contracts.Diagnostics;

namespace TrigunAeroOS.Infrastructure.Diagnostics;

/// <summary>Reads version information from assembly metadata (APP-007).</summary>
internal sealed class AssemblyApplicationInfoProvider(Assembly entryAssembly, AppEnvironment environment)
    : IApplicationInfoProvider
{
    public ApplicationInfo GetApplicationInfo()
    {
        var product = entryAssembly.GetCustomAttribute<AssemblyProductAttribute>()?.Product ?? "Trigun AeroOS";
        var version = entryAssembly.GetCustomAttribute<AssemblyInformationalVersionAttribute>()?.InformationalVersion
                      ?? entryAssembly.GetName().Version?.ToString()
                      ?? "unknown";

        return new ApplicationInfo(product, version, environment.ToString(), RuntimeInformation.FrameworkDescription);
    }
}

using TrigunAeroOS.Contracts.Diagnostics;

namespace TrigunAeroOS.Application.Diagnostics;

/// <summary>Supplies version and build information (APP-007).</summary>
public interface IApplicationInfoProvider
{
    ApplicationInfo GetApplicationInfo();
}

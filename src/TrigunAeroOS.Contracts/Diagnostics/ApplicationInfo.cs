namespace TrigunAeroOS.Contracts.Diagnostics;

/// <summary>Version and build information shown to operators and written to diagnostics (APP-007).</summary>
/// <param name="ProductName">Product display name.</param>
/// <param name="Version">Informational version, for example <c>0.1.0-phase1+abc1234</c>.</param>
/// <param name="EnvironmentName">The running environment, such as Development or Production.</param>
/// <param name="RuntimeVersion">The .NET runtime description.</param>
public sealed record ApplicationInfo(
    string ProductName,
    string Version,
    string EnvironmentName,
    string RuntimeVersion);

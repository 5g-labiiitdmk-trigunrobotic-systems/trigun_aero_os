using CommunityToolkit.Mvvm.ComponentModel;
using TrigunAeroOS.Application.Diagnostics;

namespace TrigunAeroOS.Desktop.ViewModels;

/// <summary>
/// View model for the minimal engineering shell. It only displays build information;
/// it exposes no vehicle, mission or flight commands.
/// </summary>
public sealed partial class ShellViewModel : ObservableObject
{
    public ShellViewModel(IApplicationInfoProvider applicationInfoProvider)
    {
        ArgumentNullException.ThrowIfNull(applicationInfoProvider);

        var info = applicationInfoProvider.GetApplicationInfo();
        Title = info.ProductName;
        Version = info.Version;
        EnvironmentName = info.EnvironmentName;
        RuntimeVersion = info.RuntimeVersion;
    }

    public string Title { get; }

    public string Version { get; }

    public string EnvironmentName { get; }

    public string RuntimeVersion { get; }
}

using System.Security.Principal;
using TrigunAeroOS.Application.Abstractions.Security;

namespace TrigunAeroOS.Infrastructure.Security;

/// <summary>
/// Reports whether the process runs elevated as a Windows administrator. Used only by the
/// administrator recovery tool: a person who can elevate on the PC already controls its files,
/// so this gate adds no new power while keeping ordinary users out.
/// </summary>
internal sealed class WindowsOperatingSystemAdministrator : IOperatingSystemAdministrator
{
    public bool IsCurrentProcessElevated()
    {
        if (!OperatingSystem.IsWindows())
        {
            return false;
        }

        using var identity = WindowsIdentity.GetCurrent();
        return new WindowsPrincipal(identity).IsInRole(WindowsBuiltInRole.Administrator);
    }
}

namespace TrigunAeroOS.Application.Abstractions.Security;

/// <summary>Tells whether the current process runs with operating-system administrator rights.</summary>
public interface IOperatingSystemAdministrator
{
    bool IsCurrentProcessElevated();
}

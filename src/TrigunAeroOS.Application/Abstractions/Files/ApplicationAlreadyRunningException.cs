namespace TrigunAeroOS.Application.Abstractions.Files;

/// <summary>
/// Another copy of Trigun AeroOS (or the admin tool) already has the shared data folder open,
/// possibly under another Windows user. Two copies would each treat the other's live recording
/// and sign-in as left over from a crash, so the second copy must not start.
/// </summary>
public sealed class ApplicationAlreadyRunningException : Exception
{
    public ApplicationAlreadyRunningException()
        : base("Trigun AeroOS is already open on this computer, possibly by another Windows user. Close it there first.")
    {
    }

    public ApplicationAlreadyRunningException(string message)
        : base(message)
    {
    }

    public ApplicationAlreadyRunningException(string message, Exception innerException)
        : base(message, innerException)
    {
    }
}

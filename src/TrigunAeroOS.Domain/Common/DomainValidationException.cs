namespace TrigunAeroOS.Domain.Common;

/// <summary>
/// Thrown when an operation would break a domain invariant. Messages name the rule that failed
/// and never include user-supplied values, so they are safe to log.
/// </summary>
public sealed class DomainValidationException : Exception
{
    public DomainValidationException()
    {
    }

    public DomainValidationException(string message)
        : base(message)
    {
    }

    public DomainValidationException(string message, Exception innerException)
        : base(message, innerException)
    {
    }
}

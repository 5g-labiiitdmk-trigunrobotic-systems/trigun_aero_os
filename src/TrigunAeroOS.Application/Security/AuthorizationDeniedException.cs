using TrigunAeroOS.Domain.Security;

namespace TrigunAeroOS.Application.Security;

/// <summary>Why an operation was refused.</summary>
public enum DenialReason
{
    NotSignedIn = 0,
    SessionExpired = 1,
    SessionLocked = 2,
    PasswordChangeRequired = 3,
    AccountDisabled = 4,
    MissingPermission = 5,
    RuleViolation = 6,
}

/// <summary>Thrown when the current user may not perform an operation (deny by default).</summary>
public sealed class AuthorizationDeniedException : Exception
{
    public AuthorizationDeniedException()
    {
    }

    public AuthorizationDeniedException(string message)
        : base(message)
    {
    }

    public AuthorizationDeniedException(string message, Exception innerException)
        : base(message, innerException)
    {
    }

    public AuthorizationDeniedException(DenialReason reason, Permission? permission, string message)
        : base(message)
    {
        Reason = reason;
        Permission = permission;
    }

    public DenialReason Reason { get; }

    public Permission? Permission { get; }
}

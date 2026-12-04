namespace TrigunAeroOS.Application.Security;

public enum SignInOutcome
{
    Succeeded = 0,

    /// <summary>Unknown user or wrong password. The two are deliberately indistinguishable.</summary>
    InvalidCredentials = 1,

    /// <summary>Too many failures; try again after <see cref="SignInResult.LockedUntilUtc"/>.</summary>
    LockedOut = 2,

    /// <summary>Right password, but an administrator has deactivated the account.</summary>
    AccountDisabled = 3,
}

public sealed record SignInResult(SignInOutcome Outcome, SessionPrincipal? Principal = null, bool MustChangePassword = false, DateTimeOffset? LockedUntilUtc = null)
{
    public bool Succeeded => Outcome == SignInOutcome.Succeeded;
}

/// <summary>Result of a password change or setup step. <see cref="Error"/> is safe to show.</summary>
public sealed record OperationResult(bool Succeeded, string? Error = null)
{
    public static OperationResult Ok { get; } = new(true);

    public static OperationResult Fail(string error) => new(false, error);
}

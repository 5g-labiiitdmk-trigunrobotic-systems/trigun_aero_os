using TrigunAeroOS.Domain.Common;

namespace TrigunAeroOS.Domain.Security;

/// <summary>
/// A user's password hash and sign-in failure state, kept apart from <see cref="Users.User"/> so
/// that code reading user profiles never touches credential material (least privilege).
/// The hash is an opaque PHC string produced by the password hasher; the plain password is never stored.
/// </summary>
public sealed class UserCredential
{
    public const int MaxHashLength = 512;

    private UserCredential(Guid userId, string passwordHash, DateTimeOffset passwordChangedAtUtc, bool mustChangePassword, int failedAttempts, DateTimeOffset? lockedUntilUtc)
    {
        UserId = userId;
        PasswordHash = passwordHash;
        PasswordChangedAtUtc = passwordChangedAtUtc;
        MustChangePassword = mustChangePassword;
        FailedAttempts = failedAttempts;
        LockedUntilUtc = lockedUntilUtc;
    }

    public Guid UserId { get; }

    public string PasswordHash { get; private set; }

    public DateTimeOffset PasswordChangedAtUtc { get; private set; }

    /// <summary>Set when an administrator assigned the password, so the user must choose their own.</summary>
    public bool MustChangePassword { get; private set; }

    public int FailedAttempts { get; private set; }

    public DateTimeOffset? LockedUntilUtc { get; private set; }

    public static UserCredential Create(Guid userId, string passwordHash, bool mustChangePassword, DateTimeOffset nowUtc) =>
        new(Guard.NotEmpty(userId, nameof(UserId)), ValidateHash(passwordHash), Guard.Utc(nowUtc, nameof(nowUtc)), mustChangePassword, 0, null);

    public static UserCredential Rehydrate(Guid userId, string passwordHash, DateTimeOffset passwordChangedAtUtc, bool mustChangePassword, int failedAttempts, DateTimeOffset? lockedUntilUtc)
    {
        if (failedAttempts < 0)
        {
            throw new DomainValidationException("Failed attempt count cannot be negative.");
        }

        return new UserCredential(
            Guard.NotEmpty(userId, nameof(UserId)),
            ValidateHash(passwordHash),
            Guard.Utc(passwordChangedAtUtc, nameof(PasswordChangedAtUtc)),
            mustChangePassword,
            failedAttempts,
            lockedUntilUtc is { } locked ? Guard.Utc(locked, nameof(LockedUntilUtc)) : null);
    }

    public bool IsLockedOut(DateTimeOffset nowUtc) => LockedUntilUtc is { } until && nowUtc < until;

    /// <summary>Records a failed sign-in and applies the lockout policy. Returns the new lock end, if any.</summary>
    public DateTimeOffset? RecordFailure(LockoutPolicy policy, DateTimeOffset nowUtc)
    {
        ArgumentNullException.ThrowIfNull(policy);
        Guard.Utc(nowUtc, nameof(nowUtc));
        FailedAttempts++;
        var lockout = policy.LockoutFor(FailedAttempts);
        LockedUntilUtc = lockout > TimeSpan.Zero ? nowUtc + lockout : null;
        return LockedUntilUtc;
    }

    public void RecordSuccess()
    {
        FailedAttempts = 0;
        LockedUntilUtc = null;
    }

    /// <summary>Replaces the hash. <paramref name="setByAdministrator"/> forces a change at next sign-in.</summary>
    public void SetPassword(string passwordHash, bool setByAdministrator, DateTimeOffset nowUtc)
    {
        PasswordHash = ValidateHash(passwordHash);
        PasswordChangedAtUtc = Guard.Utc(nowUtc, nameof(nowUtc));
        MustChangePassword = setByAdministrator;
        FailedAttempts = 0;
        LockedUntilUtc = null;
    }

    /// <summary>Upgrades the stored hash to current parameters without changing the password.</summary>
    public void Rehash(string passwordHash) => PasswordHash = ValidateHash(passwordHash);

    private static string ValidateHash(string hash)
    {
        if (string.IsNullOrWhiteSpace(hash) || hash.Length > MaxHashLength || !hash.StartsWith('$'))
        {
            throw new DomainValidationException("Password hash is not in the expected encoded form.");
        }

        return hash;
    }
}

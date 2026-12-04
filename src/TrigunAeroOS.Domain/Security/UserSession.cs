using TrigunAeroOS.Domain.Common;

namespace TrigunAeroOS.Domain.Security;

/// <summary>Why a session ended.</summary>
public enum SessionEndReason
{
    None = 0,
    SignedOut = 1,
    IdleTimeout = 2,
    AbsoluteTimeout = 3,
    Revoked = 4,
    ApplicationClosed = 5,
}

/// <summary>
/// A signed-in session (IAM-006). It has an idle timeout, refreshed by activity, and an absolute
/// timeout that activity cannot extend. A session can be locked, which keeps it but requires the
/// same user's password to continue.
/// </summary>
public sealed class UserSession
{
    private UserSession(Guid id, Guid userId, DateTimeOffset createdAtUtc, DateTimeOffset lastActivityUtc, DateTimeOffset absoluteExpiryUtc, TimeSpan idleTimeout, bool isLocked, DateTimeOffset? endedAtUtc, SessionEndReason endReason)
    {
        Id = id;
        UserId = userId;
        CreatedAtUtc = createdAtUtc;
        LastActivityUtc = lastActivityUtc;
        AbsoluteExpiryUtc = absoluteExpiryUtc;
        IdleTimeout = idleTimeout;
        IsLocked = isLocked;
        EndedAtUtc = endedAtUtc;
        EndReason = endReason;
    }

    public Guid Id { get; }

    public Guid UserId { get; }

    public DateTimeOffset CreatedAtUtc { get; }

    public DateTimeOffset LastActivityUtc { get; private set; }

    public DateTimeOffset AbsoluteExpiryUtc { get; }

    public TimeSpan IdleTimeout { get; }

    public bool IsLocked { get; private set; }

    public DateTimeOffset? EndedAtUtc { get; private set; }

    public SessionEndReason EndReason { get; private set; }

    public bool IsEnded => EndedAtUtc is not null;

    public static UserSession Start(Guid id, Guid userId, TimeSpan idleTimeout, TimeSpan absoluteLifetime, DateTimeOffset nowUtc)
    {
        Guard.Utc(nowUtc, nameof(nowUtc));
        if (idleTimeout <= TimeSpan.Zero || absoluteLifetime <= TimeSpan.Zero || idleTimeout > absoluteLifetime)
        {
            throw new DomainValidationException("Session timeouts must be positive, and the idle timeout must not exceed the absolute lifetime.");
        }

        return new UserSession(Guard.NotEmpty(id, nameof(Id)), Guard.NotEmpty(userId, nameof(UserId)), nowUtc, nowUtc, nowUtc + absoluteLifetime, idleTimeout, false, null, SessionEndReason.None);
    }

    public static UserSession Rehydrate(Guid id, Guid userId, DateTimeOffset createdAtUtc, DateTimeOffset lastActivityUtc, DateTimeOffset absoluteExpiryUtc, TimeSpan idleTimeout, bool isLocked, DateTimeOffset? endedAtUtc, SessionEndReason endReason)
    {
        Guard.Defined(endReason, nameof(EndReason));
        if (idleTimeout <= TimeSpan.Zero)
        {
            throw new DomainValidationException("Session idle timeout must be positive.");
        }

        if ((endedAtUtc is null) != (endReason == SessionEndReason.None))
        {
            throw new DomainValidationException("Session end time and end reason must be set together.");
        }

        return new UserSession(
            Guard.NotEmpty(id, nameof(Id)),
            Guard.NotEmpty(userId, nameof(UserId)),
            Guard.Utc(createdAtUtc, nameof(CreatedAtUtc)),
            Guard.Utc(lastActivityUtc, nameof(LastActivityUtc)),
            Guard.Utc(absoluteExpiryUtc, nameof(AbsoluteExpiryUtc)),
            idleTimeout,
            isLocked,
            endedAtUtc is { } ended ? Guard.Utc(ended, nameof(EndedAtUtc)) : null,
            endReason);
    }

    /// <summary>Returns why the session is no longer valid at <paramref name="nowUtc"/>, or None if it is.</summary>
    public SessionEndReason ExpiryReason(DateTimeOffset nowUtc)
    {
        if (IsEnded)
        {
            return EndReason;
        }

        if (nowUtc >= AbsoluteExpiryUtc)
        {
            return SessionEndReason.AbsoluteTimeout;
        }

        return nowUtc - LastActivityUtc >= IdleTimeout ? SessionEndReason.IdleTimeout : SessionEndReason.None;
    }

    /// <summary>True when the session may be used for an operation: not ended, not expired, not locked.</summary>
    public bool IsUsable(DateTimeOffset nowUtc) => !IsLocked && ExpiryReason(nowUtc) == SessionEndReason.None;

    public void RecordActivity(DateTimeOffset nowUtc)
    {
        if (IsUsable(nowUtc) && nowUtc > LastActivityUtc)
        {
            LastActivityUtc = nowUtc;
        }
    }

    public void Lock()
    {
        if (!IsEnded)
        {
            IsLocked = true;
        }
    }

    /// <summary>Unlocks after the caller has re-verified the user's password.</summary>
    public void Unlock(DateTimeOffset nowUtc)
    {
        if (IsEnded || ExpiryReason(nowUtc) == SessionEndReason.AbsoluteTimeout)
        {
            throw new DomainValidationException("An ended or expired session cannot be unlocked.");
        }

        IsLocked = false;
        LastActivityUtc = Guard.Utc(nowUtc, nameof(nowUtc));
    }

    public void End(SessionEndReason reason, DateTimeOffset nowUtc)
    {
        Guard.Defined(reason, nameof(reason));
        if (reason == SessionEndReason.None)
        {
            throw new DomainValidationException("A session must end with a reason.");
        }

        if (!IsEnded)
        {
            EndedAtUtc = Guard.Utc(nowUtc, nameof(nowUtc));
            EndReason = reason;
            IsLocked = false;
        }
    }
}

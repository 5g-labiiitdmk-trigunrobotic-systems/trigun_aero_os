namespace TrigunAeroOS.Domain.Security;

/// <summary>
/// Temporary lockout after repeated failed sign-ins (blueprint 11.2). Lockouts are short and grow
/// with repeated failures, so an attacker is slowed down a lot while a legitimate user is never
/// locked out for long (no easy denial of service).
/// </summary>
public sealed record LockoutPolicy(int LockAfterFailures, TimeSpan FirstLockout, TimeSpan MaxLockout)
{
    /// <summary>The 5th consecutive failure locks for 1 minute; each further failure doubles it, to at most 15 minutes.</summary>
    public static LockoutPolicy Default { get; } = new(5, TimeSpan.FromMinutes(1), TimeSpan.FromMinutes(15));

    /// <summary>Lockout length after <paramref name="failedAttempts"/> consecutive failures, or zero.</summary>
    public TimeSpan LockoutFor(int failedAttempts)
    {
        if (failedAttempts < LockAfterFailures)
        {
            return TimeSpan.Zero;
        }

        var doublings = Math.Min(failedAttempts - LockAfterFailures, 10);
        var ticks = FirstLockout.Ticks * (1L << doublings);
        return ticks >= MaxLockout.Ticks ? MaxLockout : TimeSpan.FromTicks(ticks);
    }
}

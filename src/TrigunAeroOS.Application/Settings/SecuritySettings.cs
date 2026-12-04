namespace TrigunAeroOS.Application.Settings;

/// <summary>
/// Session timing (IAM-006), bound from <c>TrigunAeroOS:Security</c>. Values are clamped by the
/// validator, so a configuration file cannot switch timeouts off. Password hashing parameters
/// and the lockout policy are fixed in code on purpose (blueprint 10.3: configuration must not
/// silently weaken security policy).
/// </summary>
public sealed class SecuritySettings
{
    public const int MinIdleMinutes = 1;
    public const int MaxIdleMinutes = 240;
    public const int MinAbsoluteHours = 1;
    public const int MaxAbsoluteHours = 24;

    /// <summary>Minutes without input before the session locks and must be re-authenticated.</summary>
    public int IdleTimeoutMinutes { get; set; } = 15;

    /// <summary>Hours after sign-in when the session ends regardless of activity.</summary>
    public int AbsoluteSessionHours { get; set; } = 12;
}

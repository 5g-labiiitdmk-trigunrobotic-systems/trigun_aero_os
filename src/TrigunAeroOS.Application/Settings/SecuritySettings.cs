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

    /// <summary>
    /// How the desktop signs in. <see cref="SignInMode.Automatic"/> is the owner's choice for now
    /// (2026-12-10: "no password part as of now"); <see cref="SignInMode.Password"/> restores the
    /// Phase 3 sign-in screen without any code change.
    /// </summary>
    public SignInMode SignInMode { get; set; } = SignInMode.Automatic;
}

/// <summary>How the desktop application signs a person in.</summary>
public enum SignInMode
{
    /// <summary>Username and password, with lockout and idle lock (Phase 3).</summary>
    Password = 0,

    /// <summary>
    /// No sign-in screen: the application opens as the local administrator account on this PC.
    /// Every action is still checked against that account's permissions and audited under it.
    /// </summary>
    Automatic = 1,
}

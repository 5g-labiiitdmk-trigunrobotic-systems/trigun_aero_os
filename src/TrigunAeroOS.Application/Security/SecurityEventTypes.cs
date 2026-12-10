namespace TrigunAeroOS.Application.Security;

/// <summary>
/// Audit event codes for security-relevant actions (IAM-005, SEC-007). Details never contain
/// passwords, hashes or typed usernames that did not match an account (a mistyped password in the
/// username box must not end up in the audit log).
/// </summary>
public static class SecurityEventTypes
{
    public const string SignedIn = "auth.signed_in";
    public const string LocalAdministratorCreated = "setup.local_administrator_created";
    public const string SignInFailed = "auth.sign_in_failed";
    public const string SignInBlocked = "auth.sign_in_blocked";
    public const string LockedOut = "auth.locked_out";
    public const string SignedOut = "auth.signed_out";
    public const string SessionExpired = "auth.session_expired";
    public const string SessionLocked = "auth.session_locked";
    public const string SessionUnlocked = "auth.session_unlocked";
    public const string SessionClosedOnStartup = "auth.session_closed_on_startup";
    public const string AuthorizationDenied = "auth.authorization_denied";

    public const string FirstAdministratorCreated = "setup.first_administrator_created";
    public const string AdministratorRecoveryReset = "security.administrator_recovery_reset";

    public const string UserCreated = "user.created";
    public const string UserRoleChanged = "user.role_changed";
    public const string UserDeactivated = "user.deactivated";
    public const string UserReactivated = "user.reactivated";
    public const string PasswordChanged = "user.password_changed";
    public const string PasswordReset = "user.password_reset";

    public const string BackupCreated = "system.backup_created";
    public const string DatabaseRestored = "system.database_restored";
}

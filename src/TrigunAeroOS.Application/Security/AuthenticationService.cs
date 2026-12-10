using Microsoft.Extensions.Options;
using TrigunAeroOS.Application.Abstractions.Persistence;
using TrigunAeroOS.Application.Abstractions.Security;
using TrigunAeroOS.Application.Settings;
using TrigunAeroOS.Domain.Audit;
using TrigunAeroOS.Domain.Security;
using TrigunAeroOS.Domain.Users;

namespace TrigunAeroOS.Application.Security;

/// <summary>
/// Sign-in, sign-out, session lock and password change (IAM-001, IAM-004, IAM-006).
/// Unknown usernames and wrong passwords produce the same result and take the same time,
/// so the sign-in screen does not reveal which accounts exist.
/// </summary>
public sealed class AuthenticationService(
    IUnitOfWorkFactory unitOfWorkFactory,
    IPasswordHasher passwordHasher,
    SessionContext sessionContext,
    AuthorizationService authorization,
    IOptions<AppSettings> settings,
    TimeProvider timeProvider)
{
    private readonly Lazy<string> _dummyHash = new(() => passwordHasher.Hash("dummy-password-for-timing-only"));

    public LockoutPolicy LockoutPolicy { get; init; } = LockoutPolicy.Default;

    public async Task<SignInResult> SignInAsync(string username, string password, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(username);
        ArgumentNullException.ThrowIfNull(password);
        var now = timeProvider.GetUtcNow();

        await using var uow = await unitOfWorkFactory.BeginAsync(cancellationToken).ConfigureAwait(false);

        var user = string.IsNullOrWhiteSpace(username) || username.Trim().Length > User.MaxUsernameLength
            ? null
            : await uow.Users.GetByUsernameAsync(username, cancellationToken).ConfigureAwait(false);
        var credential = user is null ? null : await uow.Credentials.GetByUserIdAsync(user.Id, cancellationToken).ConfigureAwait(false);

        if (user is null || credential is null)
        {
            // Spend the same hashing time as a real check so timing does not reveal unknown usernames.
            passwordHasher.Verify(password, _dummyHash.Value);
            await AuditAsync(uow, null, SecurityEventTypes.SignInFailed, now, cancellationToken, ("reason", "unknown_user")).ConfigureAwait(false);
            await uow.CommitAsync(cancellationToken).ConfigureAwait(false);
            return new SignInResult(SignInOutcome.InvalidCredentials);
        }

        if (credential.IsLockedOut(now))
        {
            await AuditAsync(uow, user.Id, SecurityEventTypes.SignInBlocked, now, cancellationToken, ("lockedUntilUtc", credential.LockedUntilUtc)).ConfigureAwait(false);
            await uow.CommitAsync(cancellationToken).ConfigureAwait(false);
            return new SignInResult(SignInOutcome.LockedOut, LockedUntilUtc: credential.LockedUntilUtc);
        }

        var check = passwordHasher.Verify(password, credential.PasswordHash);
        if (check == PasswordCheck.Mismatch)
        {
            var lockedUntil = credential.RecordFailure(LockoutPolicy, now);
            await uow.Credentials.UpdateAsync(credential, cancellationToken).ConfigureAwait(false);
            await AuditAsync(uow, user.Id, SecurityEventTypes.SignInFailed, now, cancellationToken, ("reason", "wrong_password"), ("failedAttempts", credential.FailedAttempts)).ConfigureAwait(false);
            if (lockedUntil is not null)
            {
                await AuditAsync(uow, user.Id, SecurityEventTypes.LockedOut, now, cancellationToken, ("lockedUntilUtc", lockedUntil)).ConfigureAwait(false);
            }

            await uow.CommitAsync(cancellationToken).ConfigureAwait(false);
            return lockedUntil is null
                ? new SignInResult(SignInOutcome.InvalidCredentials)
                : new SignInResult(SignInOutcome.LockedOut, LockedUntilUtc: lockedUntil);
        }

        if (!user.IsActive)
        {
            await AuditAsync(uow, user.Id, SecurityEventTypes.SignInFailed, now, cancellationToken, ("reason", "account_disabled")).ConfigureAwait(false);
            await uow.CommitAsync(cancellationToken).ConfigureAwait(false);
            return new SignInResult(SignInOutcome.AccountDisabled);
        }

        credential.RecordSuccess();
        if (check == PasswordCheck.MatchNeedsRehash)
        {
            credential.Rehash(passwordHasher.Hash(password));
        }

        await uow.Credentials.UpdateAsync(credential, cancellationToken).ConfigureAwait(false);

        // One session per desktop: end whatever was signed in before.
        await EndCurrentSessionAsync(uow, SessionEndReason.SignedOut, now, cancellationToken).ConfigureAwait(false);

        var security = settings.Value.Security ?? new SecuritySettings();
        var session = UserSession.Start(
            Guid.NewGuid(),
            user.Id,
            TimeSpan.FromMinutes(security.IdleTimeoutMinutes),
            TimeSpan.FromHours(security.AbsoluteSessionHours),
            now);
        await uow.Sessions.AddAsync(session, cancellationToken).ConfigureAwait(false);
        await AuditAsync(uow, user.Id, SecurityEventTypes.SignedIn, now, cancellationToken, ("sessionId", session.Id)).ConfigureAwait(false);
        await uow.CommitAsync(cancellationToken).ConfigureAwait(false);

        var principal = new SessionPrincipal(session.Id, user.Id, user.Username, user.DisplayName, user.Role);
        sessionContext.Set(principal);
        return new SignInResult(SignInOutcome.Succeeded, principal, credential.MustChangePassword);
    }

    /// <summary>Username of the account the application opens as when sign-in is automatic.</summary>
    public const string LocalAdministratorUsername = "local-admin";

    /// <summary>
    /// Opens a session without a password, when settings choose <see cref="SignInMode.Automatic"/>.
    /// It uses the <see cref="LocalAdministratorUsername"/> account, or on an empty database creates
    /// it with a random password that is never shown or stored anywhere else, so nobody can sign in
    /// as it with a password. If other accounts exist but that one does not, the oldest active
    /// administrator is used. The session and its start are audited like any other sign-in.
    /// </summary>
    public async Task<SignInResult> SignInAutomaticallyAsync(CancellationToken cancellationToken)
    {
        var security = settings.Value.Security ?? new SecuritySettings();
        if (security.SignInMode != SignInMode.Automatic)
        {
            throw new AuthorizationDeniedException(DenialReason.RuleViolation, null, "Automatic sign-in is switched off in settings.");
        }

        var now = timeProvider.GetUtcNow();
        await using var uow = await unitOfWorkFactory.BeginAsync(cancellationToken).ConfigureAwait(false);
        var user = await uow.Users.GetByUsernameAsync(LocalAdministratorUsername, cancellationToken).ConfigureAwait(false);
        if (user is null && await uow.Users.CountAsync(cancellationToken).ConfigureAwait(false) == 0)
        {
            user = User.Create(Guid.NewGuid(), LocalAdministratorUsername, "Local administrator", UserRole.Administrator, now);
            var unusablePassword = Convert.ToBase64String(System.Security.Cryptography.RandomNumberGenerator.GetBytes(32));
            await uow.Users.AddAsync(user, cancellationToken).ConfigureAwait(false);
            await uow.Credentials.AddAsync(UserCredential.Create(user.Id, passwordHasher.Hash(unusablePassword), mustChangePassword: false, now), cancellationToken).ConfigureAwait(false);
            await AuditAsync(uow, user.Id, SecurityEventTypes.LocalAdministratorCreated, now, cancellationToken).ConfigureAwait(false);
        }
        else if (user is null)
        {
            var users = await uow.Users.ListAsync(new PageRequest(0, PageRequest.MaxPageSize), cancellationToken).ConfigureAwait(false);
            user = users.Where(u => u.IsActive && u.Role == UserRole.Administrator).OrderBy(u => u.CreatedAtUtc).FirstOrDefault();
        }

        if (user is null || !user.IsActive || user.Role != UserRole.Administrator)
        {
            await AuditAsync(uow, user?.Id, SecurityEventTypes.SignInFailed, now, cancellationToken, ("reason", "no_local_administrator"), ("mode", "automatic")).ConfigureAwait(false);
            await uow.CommitAsync(cancellationToken).ConfigureAwait(false);
            return new SignInResult(SignInOutcome.AccountDisabled);
        }

        await EndCurrentSessionAsync(uow, SessionEndReason.SignedOut, now, cancellationToken).ConfigureAwait(false);
        var session = UserSession.Start(
            Guid.NewGuid(),
            user.Id,
            TimeSpan.FromMinutes(security.IdleTimeoutMinutes),
            TimeSpan.FromHours(security.AbsoluteSessionHours),
            now);
        await uow.Sessions.AddAsync(session, cancellationToken).ConfigureAwait(false);
        await AuditAsync(uow, user.Id, SecurityEventTypes.SignedIn, now, cancellationToken, ("sessionId", session.Id), ("mode", "automatic")).ConfigureAwait(false);
        await uow.CommitAsync(cancellationToken).ConfigureAwait(false);

        var principal = new SessionPrincipal(session.Id, user.Id, user.Username, user.DisplayName, user.Role);
        sessionContext.Set(principal);
        return new SignInResult(SignInOutcome.Succeeded, principal);
    }

    public async Task SignOutAsync(CancellationToken cancellationToken)
    {
        var now = timeProvider.GetUtcNow();
        await using var uow = await unitOfWorkFactory.BeginAsync(cancellationToken).ConfigureAwait(false);
        await EndCurrentSessionAsync(uow, SessionEndReason.SignedOut, now, cancellationToken).ConfigureAwait(false);
        await uow.CommitAsync(cancellationToken).ConfigureAwait(false);
        sessionContext.Set(null);
    }

    /// <summary>Ends the current session because the application is closing.</summary>
    public async Task EndSessionOnExitAsync(CancellationToken cancellationToken)
    {
        if (sessionContext.Current is null)
        {
            return;
        }

        var now = timeProvider.GetUtcNow();
        await using var uow = await unitOfWorkFactory.BeginAsync(cancellationToken).ConfigureAwait(false);
        await EndCurrentSessionAsync(uow, SessionEndReason.ApplicationClosed, now, cancellationToken).ConfigureAwait(false);
        await uow.CommitAsync(cancellationToken).ConfigureAwait(false);
        sessionContext.Set(null);
    }

    /// <summary>
    /// Startup clean-up (APP-006): sessions left open by a crash are ended. A session can never
    /// survive an application restart, so every start begins signed out.
    /// </summary>
    public async Task<int> CloseOrphanedSessionsAsync(CancellationToken cancellationToken)
    {
        var now = timeProvider.GetUtcNow();
        await using var uow = await unitOfWorkFactory.BeginAsync(cancellationToken).ConfigureAwait(false);
        var open = await uow.Sessions.ListOpenAsync(null, cancellationToken).ConfigureAwait(false);
        foreach (var session in open)
        {
            session.End(SessionEndReason.ApplicationClosed, now);
            await uow.Sessions.UpdateAsync(session, cancellationToken).ConfigureAwait(false);
            await uow.AuditEvents.AppendAsync(
                AuditEvent.Create(Guid.NewGuid(), session.UserId, SecurityEventTypes.SessionClosedOnStartup, "user_session", session.Id.ToString(), now),
                cancellationToken).ConfigureAwait(false);
        }

        await uow.CommitAsync(cancellationToken).ConfigureAwait(false);
        return open.Count;
    }

    /// <summary>
    /// Returns the current session's state, ending it if it has timed out. The shell calls this on
    /// a timer. An idle timeout locks the session (IAM-006); the absolute timeout ends it.
    /// </summary>
    public async Task<SessionState> CheckSessionAsync(CancellationToken cancellationToken)
    {
        var principal = sessionContext.Current;
        if (principal is null)
        {
            return SessionState.SignedOut;
        }

        var now = timeProvider.GetUtcNow();
        await using var uow = await unitOfWorkFactory.BeginAsync(cancellationToken).ConfigureAwait(false);
        var session = await uow.Sessions.GetByIdAsync(principal.SessionId, cancellationToken).ConfigureAwait(false);
        if (session is null || session.IsEnded)
        {
            sessionContext.Set(null);
            return SessionState.SignedOut;
        }

        var expiry = session.ExpiryReason(now);
        if (expiry == SessionEndReason.AbsoluteTimeout)
        {
            session.End(expiry, now);
            await uow.Sessions.UpdateAsync(session, cancellationToken).ConfigureAwait(false);
            await AuditAsync(uow, principal.UserId, SecurityEventTypes.SessionExpired, now, cancellationToken, ("reason", expiry.ToString())).ConfigureAwait(false);
            await uow.CommitAsync(cancellationToken).ConfigureAwait(false);
            sessionContext.Set(null);
            return SessionState.SignedOut;
        }

        if (expiry == SessionEndReason.IdleTimeout && !session.IsLocked)
        {
            session.Lock();
            await uow.Sessions.UpdateAsync(session, cancellationToken).ConfigureAwait(false);
            await AuditAsync(uow, principal.UserId, SecurityEventTypes.SessionLocked, now, cancellationToken, ("reason", "idle")).ConfigureAwait(false);
            await uow.CommitAsync(cancellationToken).ConfigureAwait(false);
        }

        return session.IsLocked ? SessionState.Locked : SessionState.Active;
    }

    /// <summary>Records user input so the idle timer restarts. Cheap to call often.</summary>
    public async Task RecordActivityAsync(CancellationToken cancellationToken)
    {
        var principal = sessionContext.Current;
        if (principal is null)
        {
            return;
        }

        var now = timeProvider.GetUtcNow();
        await using var uow = await unitOfWorkFactory.BeginAsync(cancellationToken).ConfigureAwait(false);
        var session = await uow.Sessions.GetByIdAsync(principal.SessionId, cancellationToken).ConfigureAwait(false);
        if (session is null || !session.IsUsable(now))
        {
            return;
        }

        session.RecordActivity(now);
        await uow.Sessions.UpdateAsync(session, cancellationToken).ConfigureAwait(false);
        await uow.CommitAsync(cancellationToken).ConfigureAwait(false);
    }

    public async Task LockAsync(CancellationToken cancellationToken)
    {
        var principal = sessionContext.Current;
        if (principal is null)
        {
            return;
        }

        var now = timeProvider.GetUtcNow();
        await using var uow = await unitOfWorkFactory.BeginAsync(cancellationToken).ConfigureAwait(false);
        var session = await uow.Sessions.GetByIdAsync(principal.SessionId, cancellationToken).ConfigureAwait(false);
        if (session is { IsEnded: false, IsLocked: false })
        {
            session.Lock();
            await uow.Sessions.UpdateAsync(session, cancellationToken).ConfigureAwait(false);
            await AuditAsync(uow, principal.UserId, SecurityEventTypes.SessionLocked, now, cancellationToken, ("reason", "manual")).ConfigureAwait(false);
            await uow.CommitAsync(cancellationToken).ConfigureAwait(false);
        }
    }

    /// <summary>Unlocks the current session with the same user's password. Failures count toward lockout.</summary>
    public async Task<SignInResult> UnlockAsync(string password, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(password);
        var principal = sessionContext.Current;
        if (principal is null)
        {
            return new SignInResult(SignInOutcome.InvalidCredentials);
        }

        var now = timeProvider.GetUtcNow();
        await using var uow = await unitOfWorkFactory.BeginAsync(cancellationToken).ConfigureAwait(false);
        var session = await uow.Sessions.GetByIdAsync(principal.SessionId, cancellationToken).ConfigureAwait(false);
        var user = await uow.Users.GetByIdAsync(principal.UserId, cancellationToken).ConfigureAwait(false);
        var credential = await uow.Credentials.GetByUserIdAsync(principal.UserId, cancellationToken).ConfigureAwait(false);

        if (session is null || session.IsEnded || session.ExpiryReason(now) == SessionEndReason.AbsoluteTimeout || user is null || credential is null)
        {
            sessionContext.Set(null);
            return new SignInResult(SignInOutcome.InvalidCredentials);
        }

        if (credential.IsLockedOut(now))
        {
            return new SignInResult(SignInOutcome.LockedOut, LockedUntilUtc: credential.LockedUntilUtc);
        }

        if (passwordHasher.Verify(password, credential.PasswordHash) == PasswordCheck.Mismatch)
        {
            var lockedUntil = credential.RecordFailure(LockoutPolicy, now);
            await uow.Credentials.UpdateAsync(credential, cancellationToken).ConfigureAwait(false);
            await AuditAsync(uow, user.Id, SecurityEventTypes.SignInFailed, now, cancellationToken, ("reason", "wrong_password_on_unlock")).ConfigureAwait(false);
            await uow.CommitAsync(cancellationToken).ConfigureAwait(false);
            return lockedUntil is null ? new SignInResult(SignInOutcome.InvalidCredentials) : new SignInResult(SignInOutcome.LockedOut, LockedUntilUtc: lockedUntil);
        }

        if (!user.IsActive)
        {
            session.End(SessionEndReason.Revoked, now);
            await uow.Sessions.UpdateAsync(session, cancellationToken).ConfigureAwait(false);
            await uow.CommitAsync(cancellationToken).ConfigureAwait(false);
            sessionContext.Set(null);
            return new SignInResult(SignInOutcome.AccountDisabled);
        }

        credential.RecordSuccess();
        session.Unlock(now);
        await uow.Credentials.UpdateAsync(credential, cancellationToken).ConfigureAwait(false);
        await uow.Sessions.UpdateAsync(session, cancellationToken).ConfigureAwait(false);
        await AuditAsync(uow, user.Id, SecurityEventTypes.SessionUnlocked, now, cancellationToken).ConfigureAwait(false);
        await uow.CommitAsync(cancellationToken).ConfigureAwait(false);
        return new SignInResult(SignInOutcome.Succeeded, principal, credential.MustChangePassword);
    }

    /// <summary>Changes the signed-in user's own password after checking the current one (IAM-004).</summary>
    public async Task<OperationResult> ChangeOwnPasswordAsync(string currentPassword, string newPassword, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(currentPassword);
        var actor = await authorization.RequireSignedInAsync(cancellationToken).ConfigureAwait(false);

        if (PasswordPolicy.Check(newPassword, actor.Username) is { } problem)
        {
            return OperationResult.Fail(problem);
        }

        if (string.Equals(currentPassword, newPassword, StringComparison.Ordinal))
        {
            return OperationResult.Fail("The new password must be different from the current one.");
        }

        var now = timeProvider.GetUtcNow();
        await using var uow = await unitOfWorkFactory.BeginAsync(cancellationToken).ConfigureAwait(false);
        var credential = await uow.Credentials.GetByUserIdAsync(actor.UserId, cancellationToken).ConfigureAwait(false)
                         ?? throw new AuthorizationDeniedException(DenialReason.AccountDisabled, null, "This account has no password set.");

        if (credential.IsLockedOut(now))
        {
            return OperationResult.Fail("Too many failed attempts. Try again later.");
        }

        if (passwordHasher.Verify(currentPassword, credential.PasswordHash) == PasswordCheck.Mismatch)
        {
            credential.RecordFailure(LockoutPolicy, now);
            await uow.Credentials.UpdateAsync(credential, cancellationToken).ConfigureAwait(false);
            await AuditAsync(uow, actor.UserId, SecurityEventTypes.SignInFailed, now, cancellationToken, ("reason", "wrong_password_on_change")).ConfigureAwait(false);
            await uow.CommitAsync(cancellationToken).ConfigureAwait(false);
            return OperationResult.Fail("The current password is not correct.");
        }

        credential.SetPassword(passwordHasher.Hash(newPassword), setByAdministrator: false, now);
        await uow.Credentials.UpdateAsync(credential, cancellationToken).ConfigureAwait(false);
        await AuditAsync(uow, actor.UserId, SecurityEventTypes.PasswordChanged, now, cancellationToken).ConfigureAwait(false);
        await uow.CommitAsync(cancellationToken).ConfigureAwait(false);
        return OperationResult.Ok;
    }

    private async Task EndCurrentSessionAsync(IUnitOfWork uow, SessionEndReason reason, DateTimeOffset now, CancellationToken cancellationToken)
    {
        var principal = sessionContext.Current;
        if (principal is null)
        {
            return;
        }

        var session = await uow.Sessions.GetByIdAsync(principal.SessionId, cancellationToken).ConfigureAwait(false);
        if (session is { IsEnded: false })
        {
            session.End(reason, now);
            await uow.Sessions.UpdateAsync(session, cancellationToken).ConfigureAwait(false);
            await AuditAsync(uow, principal.UserId, SecurityEventTypes.SignedOut, now, cancellationToken, ("reason", reason.ToString())).ConfigureAwait(false);
        }
    }

    private static Task AuditAsync(IUnitOfWork uow, Guid? userId, string type, DateTimeOffset now, CancellationToken cancellationToken, params (string Key, object? Value)[] details) =>
        uow.AuditEvents.AppendAsync(
            AuditEvent.Create(Guid.NewGuid(), userId, type, userId is null ? null : "user", userId?.ToString(), now, details.Length == 0 ? null : AuditDetails.Of(details)),
            cancellationToken);
}

/// <summary>What the shell should show.</summary>
public enum SessionState
{
    SignedOut = 0,
    Active = 1,
    Locked = 2,
}

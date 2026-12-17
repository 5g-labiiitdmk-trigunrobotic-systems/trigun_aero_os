using TrigunAeroOS.Application.Abstractions.Persistence;
using TrigunAeroOS.Domain.Audit;
using TrigunAeroOS.Domain.Security;
using TrigunAeroOS.Domain.Users;

namespace TrigunAeroOS.Application.Security;

/// <summary>The user an operation runs as, after authorization.</summary>
public sealed record AuthorizedUser(Guid UserId, Guid SessionId, string Username, UserRole Role);

/// <summary>
/// Enforces permissions inside application services, not just in the UI (IAM-003, SEC-004).
/// Every check re-reads the session, user and credential from the database, so a role change,
/// deactivation, sign-out elsewhere or timeout takes effect on the very next operation.
/// Anything not explicitly granted is denied, and denials are audited.
/// </summary>
public sealed class AuthorizationService(IUnitOfWorkFactory unitOfWorkFactory, SessionContext sessionContext, TimeProvider timeProvider)
{
    public Task<AuthorizedUser> RequireAsync(Permission permission, CancellationToken cancellationToken) =>
        CheckAsync(permission, allowPasswordChangePending: false, cancellationToken);

    /// <summary>For changing one's own password: needs a valid session but no permission, and works while a change is pending.</summary>
    public Task<AuthorizedUser> RequireSignedInAsync(CancellationToken cancellationToken) =>
        CheckAsync(permission: null, allowPasswordChangePending: true, cancellationToken);

    private async Task<AuthorizedUser> CheckAsync(Permission? permission, bool allowPasswordChangePending, CancellationToken cancellationToken)
    {
        var principal = sessionContext.Current;
        var now = timeProvider.GetUtcNow();

        await using var uow = await unitOfWorkFactory.BeginAsync(cancellationToken).ConfigureAwait(false);

        if (principal is null)
        {
            await DenyAsync(uow, null, DenialReason.NotSignedIn, permission, now, cancellationToken).ConfigureAwait(false);
            throw Denied(DenialReason.NotSignedIn, permission);
        }

        var session = await uow.Sessions.GetByIdAsync(principal.SessionId, cancellationToken).ConfigureAwait(false);
        var expiry = session?.ExpiryReason(now) ?? SessionEndReason.Revoked;

        // Idle timeout locks rather than ends (IAM-006), the same as the shell's timer, so the
        // result does not depend on whether the timer or a user action notices first.
        if (session is not null && expiry == SessionEndReason.IdleTimeout)
        {
            if (!session.IsLocked)
            {
                session.Lock();
                await uow.Sessions.UpdateAsync(session, cancellationToken).ConfigureAwait(false);
                await uow.AuditEvents.AppendAsync(
                    AuditEvent.Create(Guid.NewGuid(), principal.UserId, SecurityEventTypes.SessionLocked, "user_session", principal.SessionId.ToString(), now, AuditDetails.Of(("reason", "idle"))),
                    cancellationToken).ConfigureAwait(false);
                await uow.CommitAsync(cancellationToken).ConfigureAwait(false);
            }

            throw Denied(DenialReason.SessionLocked, permission);
        }

        if (session is null || expiry != SessionEndReason.None)
        {
            if (session is { IsEnded: false })
            {
                session.End(expiry, now);
                await uow.Sessions.UpdateAsync(session, cancellationToken).ConfigureAwait(false);
                await uow.AuditEvents.AppendAsync(
                    AuditEvent.Create(Guid.NewGuid(), principal.UserId, SecurityEventTypes.SessionExpired, "user_session", principal.SessionId.ToString(), now, AuditDetails.Of(("reason", expiry.ToString()))),
                    cancellationToken).ConfigureAwait(false);
                await uow.CommitAsync(cancellationToken).ConfigureAwait(false);
            }

            sessionContext.Set(null);
            throw Denied(DenialReason.SessionExpired, permission);
        }

        if (session.IsLocked)
        {
            throw Denied(DenialReason.SessionLocked, permission);
        }

        var user = await uow.Users.GetByIdAsync(principal.UserId, cancellationToken).ConfigureAwait(false);
        if (user is null || !user.IsActive)
        {
            await DenyAsync(uow, principal.UserId, DenialReason.AccountDisabled, permission, now, cancellationToken).ConfigureAwait(false);
            throw Denied(DenialReason.AccountDisabled, permission);
        }

        var credential = await uow.Credentials.GetByUserIdAsync(user.Id, cancellationToken).ConfigureAwait(false);
        if (!allowPasswordChangePending && (credential is null || credential.MustChangePassword))
        {
            throw Denied(DenialReason.PasswordChangeRequired, permission);
        }

        if (permission is { } required && !RolePermissions.Grants(user.Role, required))
        {
            await DenyAsync(uow, user.Id, DenialReason.MissingPermission, permission, now, cancellationToken).ConfigureAwait(false);
            throw Denied(DenialReason.MissingPermission, permission);
        }

        session.RecordActivity(now);
        try
        {
            await uow.Sessions.UpdateAsync(session, cancellationToken).ConfigureAwait(false);
            await uow.CommitAsync(cancellationToken).ConfigureAwait(false);
        }
        catch (PersistenceException ex) when (ex.Kind == PersistenceErrorKind.StorageFull)
        {
            // On a full disk the activity time cannot be saved. Every check above still passed, so
            // the operation goes ahead: otherwise nobody could stop a recording, read the flight
            // history or free space once the disk fills. An unsaved activity time can only make the
            // idle timeout end the session sooner, never later (Phase 8, storage pressure).
        }

        return new AuthorizedUser(user.Id, session.Id, user.Username, user.Role);
    }

    private static async Task DenyAsync(IUnitOfWork uow, Guid? userId, DenialReason reason, Permission? permission, DateTimeOffset now, CancellationToken cancellationToken)
    {
        await uow.AuditEvents.AppendAsync(
            AuditEvent.Create(Guid.NewGuid(), userId, SecurityEventTypes.AuthorizationDenied, null, null, now, AuditDetails.Of(("reason", reason.ToString()), ("permission", permission?.ToString()))),
            cancellationToken).ConfigureAwait(false);
        await uow.CommitAsync(cancellationToken).ConfigureAwait(false);
    }

    private static AuthorizationDeniedException Denied(DenialReason reason, Permission? permission) =>
        new(reason, permission, reason switch
        {
            DenialReason.NotSignedIn => "You need to sign in first.",
            DenialReason.SessionExpired => "Your session has ended. Sign in again.",
            DenialReason.SessionLocked => "The session is locked. Unlock it to continue.",
            DenialReason.PasswordChangeRequired => "You must change your password before continuing.",
            DenialReason.AccountDisabled => "This account is disabled.",
            _ => "You do not have permission to do this.",
        });
}

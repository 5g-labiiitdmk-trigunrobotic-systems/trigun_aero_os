using TrigunAeroOS.Application.Abstractions.Persistence;
using TrigunAeroOS.Application.Abstractions.Security;
using TrigunAeroOS.Application.Security;
using TrigunAeroOS.Domain.Audit;
using TrigunAeroOS.Domain.Common;
using TrigunAeroOS.Domain.Security;
using TrigunAeroOS.Domain.Users;

namespace TrigunAeroOS.Application.Users;

/// <summary>
/// Account administration (IAM-004). Every operation requires <see cref="Permission.ManageUsers"/>
/// and is audited. Two safety rules: an administrator cannot deactivate or demote themselves, and
/// the last active administrator cannot be removed, so the system is never left without one.
/// </summary>
public sealed class UserAdministrationService(
    IUnitOfWorkFactory unitOfWorkFactory,
    AuthorizationService authorization,
    IPasswordHasher passwordHasher,
    TimeProvider timeProvider)
{
    public async Task<IReadOnlyList<User>> ListAsync(PageRequest page, CancellationToken cancellationToken)
    {
        await authorization.RequireAsync(Permission.ManageUsers, cancellationToken).ConfigureAwait(false);
        await using var uow = await unitOfWorkFactory.BeginAsync(cancellationToken).ConfigureAwait(false);
        return await uow.Users.ListAsync(page, cancellationToken).ConfigureAwait(false);
    }

    /// <summary>Creates an account with a temporary password the user must change at first sign-in.</summary>
    public async Task<Guid> CreateUserAsync(string username, string displayName, UserRole role, string temporaryPassword, CancellationToken cancellationToken)
    {
        var actor = await authorization.RequireAsync(Permission.ManageUsers, cancellationToken).ConfigureAwait(false);
        if (PasswordPolicy.Check(temporaryPassword, username) is { } problem)
        {
            throw new DomainValidationException(problem);
        }

        var now = timeProvider.GetUtcNow();
        var user = User.Create(Guid.NewGuid(), username, displayName, role, now);

        await using var uow = await unitOfWorkFactory.BeginAsync(cancellationToken).ConfigureAwait(false);
        await uow.Users.AddAsync(user, cancellationToken).ConfigureAwait(false);
        await uow.Credentials.AddAsync(UserCredential.Create(user.Id, passwordHasher.Hash(temporaryPassword), mustChangePassword: true, now), cancellationToken).ConfigureAwait(false);
        await AuditAsync(uow, actor, SecurityEventTypes.UserCreated, user.Id, now, cancellationToken, ("role", role.ToString())).ConfigureAwait(false);
        await uow.CommitAsync(cancellationToken).ConfigureAwait(false);
        return user.Id;
    }

    public async Task ChangeRoleAsync(Guid userId, UserRole newRole, CancellationToken cancellationToken)
    {
        var actor = await authorization.RequireAsync(Permission.ManageUsers, cancellationToken).ConfigureAwait(false);
        var now = timeProvider.GetUtcNow();

        await using var uow = await unitOfWorkFactory.BeginAsync(cancellationToken).ConfigureAwait(false);
        var user = await RequireUserAsync(uow, userId, cancellationToken).ConfigureAwait(false);
        if (user.Role == newRole)
        {
            return;
        }

        if (user.Role == UserRole.Administrator)
        {
            if (user.Id == actor.UserId)
            {
                throw Rule("You cannot remove your own administrator role.");
            }

            await EnsureAnotherActiveAdministratorAsync(uow, user, cancellationToken).ConfigureAwait(false);
        }

        var oldRole = user.Role;
        user.ChangeRole(newRole, now);
        await uow.Users.UpdateAsync(user, cancellationToken).ConfigureAwait(false);
        await AuditAsync(uow, actor, SecurityEventTypes.UserRoleChanged, user.Id, now, cancellationToken, ("from", oldRole.ToString()), ("to", newRole.ToString())).ConfigureAwait(false);
        await uow.CommitAsync(cancellationToken).ConfigureAwait(false);
    }

    /// <summary>Deactivates an account and ends its open sessions immediately.</summary>
    public async Task DeactivateAsync(Guid userId, CancellationToken cancellationToken)
    {
        var actor = await authorization.RequireAsync(Permission.ManageUsers, cancellationToken).ConfigureAwait(false);
        if (userId == actor.UserId)
        {
            throw Rule("You cannot deactivate your own account.");
        }

        var now = timeProvider.GetUtcNow();
        await using var uow = await unitOfWorkFactory.BeginAsync(cancellationToken).ConfigureAwait(false);
        var user = await RequireUserAsync(uow, userId, cancellationToken).ConfigureAwait(false);
        if (!user.IsActive)
        {
            return;
        }

        if (user.Role == UserRole.Administrator)
        {
            await EnsureAnotherActiveAdministratorAsync(uow, user, cancellationToken).ConfigureAwait(false);
        }

        user.Deactivate(now);
        await uow.Users.UpdateAsync(user, cancellationToken).ConfigureAwait(false);
        await EndSessionsAsync(uow, user.Id, now, cancellationToken).ConfigureAwait(false);
        await AuditAsync(uow, actor, SecurityEventTypes.UserDeactivated, user.Id, now, cancellationToken).ConfigureAwait(false);
        await uow.CommitAsync(cancellationToken).ConfigureAwait(false);
    }

    public async Task ReactivateAsync(Guid userId, CancellationToken cancellationToken)
    {
        var actor = await authorization.RequireAsync(Permission.ManageUsers, cancellationToken).ConfigureAwait(false);
        var now = timeProvider.GetUtcNow();
        await using var uow = await unitOfWorkFactory.BeginAsync(cancellationToken).ConfigureAwait(false);
        var user = await RequireUserAsync(uow, userId, cancellationToken).ConfigureAwait(false);
        if (user.IsActive)
        {
            return;
        }

        user.Reactivate(now);
        await uow.Users.UpdateAsync(user, cancellationToken).ConfigureAwait(false);
        await AuditAsync(uow, actor, SecurityEventTypes.UserReactivated, user.Id, now, cancellationToken).ConfigureAwait(false);
        await uow.CommitAsync(cancellationToken).ConfigureAwait(false);
    }

    /// <summary>Sets a temporary password, clears any lockout, ends the user's sessions and forces a change at next sign-in.</summary>
    public async Task ResetPasswordAsync(Guid userId, string temporaryPassword, CancellationToken cancellationToken)
    {
        var actor = await authorization.RequireAsync(Permission.ManageUsers, cancellationToken).ConfigureAwait(false);
        var now = timeProvider.GetUtcNow();
        await using var uow = await unitOfWorkFactory.BeginAsync(cancellationToken).ConfigureAwait(false);
        var user = await RequireUserAsync(uow, userId, cancellationToken).ConfigureAwait(false);
        if (PasswordPolicy.Check(temporaryPassword, user.Username) is { } problem)
        {
            throw new DomainValidationException(problem);
        }

        var credential = await uow.Credentials.GetByUserIdAsync(user.Id, cancellationToken).ConfigureAwait(false);
        var hash = passwordHasher.Hash(temporaryPassword);
        if (credential is null)
        {
            await uow.Credentials.AddAsync(UserCredential.Create(user.Id, hash, mustChangePassword: true, now), cancellationToken).ConfigureAwait(false);
        }
        else
        {
            credential.SetPassword(hash, setByAdministrator: true, now);
            await uow.Credentials.UpdateAsync(credential, cancellationToken).ConfigureAwait(false);
        }

        if (user.Id != actor.UserId)
        {
            await EndSessionsAsync(uow, user.Id, now, cancellationToken).ConfigureAwait(false);
        }

        await AuditAsync(uow, actor, SecurityEventTypes.PasswordReset, user.Id, now, cancellationToken).ConfigureAwait(false);
        await uow.CommitAsync(cancellationToken).ConfigureAwait(false);
    }

    private static async Task<User> RequireUserAsync(IUnitOfWork uow, Guid userId, CancellationToken cancellationToken) =>
        await uow.Users.GetByIdAsync(userId, cancellationToken).ConfigureAwait(false)
        ?? throw new PersistenceException(PersistenceErrorKind.NotFound, "The user does not exist.");

    private static async Task EnsureAnotherActiveAdministratorAsync(IUnitOfWork uow, User user, CancellationToken cancellationToken)
    {
        var activeAdmins = await uow.Users.CountActiveInRoleAsync(UserRole.Administrator, cancellationToken).ConfigureAwait(false);
        if (user.IsActive && activeAdmins <= 1)
        {
            throw Rule("At least one active administrator must remain.");
        }
    }

    private static async Task EndSessionsAsync(IUnitOfWork uow, Guid userId, DateTimeOffset now, CancellationToken cancellationToken)
    {
        foreach (var session in await uow.Sessions.ListOpenAsync(userId, cancellationToken).ConfigureAwait(false))
        {
            session.End(SessionEndReason.Revoked, now);
            await uow.Sessions.UpdateAsync(session, cancellationToken).ConfigureAwait(false);
        }
    }

    private static Task AuditAsync(IUnitOfWork uow, AuthorizedUser actor, string type, Guid targetUserId, DateTimeOffset now, CancellationToken cancellationToken, params (string Key, object? Value)[] details) =>
        uow.AuditEvents.AppendAsync(
            AuditEvent.Create(Guid.NewGuid(), actor.UserId, type, "user", targetUserId.ToString(), now, details.Length == 0 ? null : AuditDetails.Of(details)),
            cancellationToken);

    private static AuthorizationDeniedException Rule(string message) => new(DenialReason.RuleViolation, Permission.ManageUsers, message);
}

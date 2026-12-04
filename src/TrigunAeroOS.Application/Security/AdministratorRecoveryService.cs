using TrigunAeroOS.Application.Abstractions.Persistence;
using TrigunAeroOS.Application.Abstractions.Security;
using TrigunAeroOS.Domain.Audit;
using TrigunAeroOS.Domain.Security;
using TrigunAeroOS.Domain.Users;

namespace TrigunAeroOS.Application.Security;

/// <summary>
/// Recovery when every administrator is locked out (ADR-0009). Only a process running with Windows
/// administrator rights may use it: such a user can already read and replace the shared data
/// folder, so trusting them adds no new path in. The account gets a temporary password that must
/// be changed at next sign-in, any lockout is cleared, the account is re-enabled, its sessions
/// end, and the action is audited.
/// </summary>
public sealed class AdministratorRecoveryService(
    IUnitOfWorkFactory unitOfWorkFactory,
    IPasswordHasher passwordHasher,
    IOperatingSystemAdministrator operatingSystem,
    TimeProvider timeProvider)
{
    public async Task<OperationResult> ResetAdministratorPasswordAsync(string username, string temporaryPassword, CancellationToken cancellationToken)
    {
        if (!operatingSystem.IsCurrentProcessElevated())
        {
            throw new AuthorizationDeniedException(DenialReason.MissingPermission, null, "Run this tool as a Windows administrator (\"Run as administrator\").");
        }

        await using var uow = await unitOfWorkFactory.BeginAsync(cancellationToken).ConfigureAwait(false);
        var user = await uow.Users.GetByUsernameAsync(username ?? string.Empty, cancellationToken).ConfigureAwait(false);
        if (user is null || user.Role != UserRole.Administrator)
        {
            return OperationResult.Fail("No administrator account has that username.");
        }

        if (PasswordPolicy.Check(temporaryPassword, user.Username) is { } problem)
        {
            return OperationResult.Fail(problem);
        }

        var now = timeProvider.GetUtcNow();
        var hash = passwordHasher.Hash(temporaryPassword);
        var credential = await uow.Credentials.GetByUserIdAsync(user.Id, cancellationToken).ConfigureAwait(false);
        if (credential is null)
        {
            await uow.Credentials.AddAsync(UserCredential.Create(user.Id, hash, mustChangePassword: true, now), cancellationToken).ConfigureAwait(false);
        }
        else
        {
            credential.SetPassword(hash, setByAdministrator: true, now);
            await uow.Credentials.UpdateAsync(credential, cancellationToken).ConfigureAwait(false);
        }

        if (!user.IsActive)
        {
            user.Reactivate(now);
            await uow.Users.UpdateAsync(user, cancellationToken).ConfigureAwait(false);
        }

        foreach (var session in await uow.Sessions.ListOpenAsync(user.Id, cancellationToken).ConfigureAwait(false))
        {
            session.End(SessionEndReason.Revoked, now);
            await uow.Sessions.UpdateAsync(session, cancellationToken).ConfigureAwait(false);
        }

        await uow.AuditEvents.AppendAsync(
            AuditEvent.Create(Guid.NewGuid(), null, SecurityEventTypes.AdministratorRecoveryReset, "user", user.Id.ToString(), now,
                AuditDetails.Of(("windowsUser", Environment.UserName), ("machine", Environment.MachineName))),
            cancellationToken).ConfigureAwait(false);
        await uow.CommitAsync(cancellationToken).ConfigureAwait(false);
        return OperationResult.Ok;
    }
}

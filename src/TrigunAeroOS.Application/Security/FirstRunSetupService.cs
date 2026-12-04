using TrigunAeroOS.Application.Abstractions.Persistence;
using TrigunAeroOS.Application.Abstractions.Security;
using TrigunAeroOS.Domain.Audit;
using TrigunAeroOS.Domain.Common;
using TrigunAeroOS.Domain.Security;
using TrigunAeroOS.Domain.Users;

namespace TrigunAeroOS.Application.Security;

/// <summary>
/// First-run setup (IAM-007): there is never a built-in or default administrator. On an empty
/// database the operator creates the first administrator with their own password. Once any user
/// exists, this service refuses to run, checked inside the same write transaction so two
/// windows cannot both create a "first" administrator.
/// </summary>
public sealed class FirstRunSetupService(IUnitOfWorkFactory unitOfWorkFactory, IPasswordHasher passwordHasher, TimeProvider timeProvider)
{
    public async Task<bool> IsSetupRequiredAsync(CancellationToken cancellationToken)
    {
        await using var uow = await unitOfWorkFactory.BeginAsync(cancellationToken).ConfigureAwait(false);
        return await uow.Users.CountAsync(cancellationToken).ConfigureAwait(false) == 0;
    }

    public async Task<OperationResult> CreateFirstAdministratorAsync(string username, string displayName, string password, CancellationToken cancellationToken)
    {
        if (PasswordPolicy.Check(password, username) is { } problem)
        {
            return OperationResult.Fail(problem);
        }

        var now = timeProvider.GetUtcNow();
        User user;
        try
        {
            user = User.Create(Guid.NewGuid(), username, displayName, UserRole.Administrator, now);
        }
        catch (DomainValidationException ex)
        {
            return OperationResult.Fail(ex.Message);
        }

        await using var uow = await unitOfWorkFactory.BeginAsync(cancellationToken).ConfigureAwait(false);
        if (await uow.Users.CountAsync(cancellationToken).ConfigureAwait(false) != 0)
        {
            throw new AuthorizationDeniedException(DenialReason.RuleViolation, null, "Setup has already been completed.");
        }

        await uow.Users.AddAsync(user, cancellationToken).ConfigureAwait(false);
        await uow.Credentials.AddAsync(UserCredential.Create(user.Id, passwordHasher.Hash(password), mustChangePassword: false, now), cancellationToken).ConfigureAwait(false);
        await uow.AuditEvents.AppendAsync(
            AuditEvent.Create(Guid.NewGuid(), user.Id, SecurityEventTypes.FirstAdministratorCreated, "user", user.Id.ToString(), now),
            cancellationToken).ConfigureAwait(false);
        await uow.CommitAsync(cancellationToken).ConfigureAwait(false);
        return OperationResult.Ok;
    }
}

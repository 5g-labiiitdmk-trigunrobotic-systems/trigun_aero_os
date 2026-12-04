using TrigunAeroOS.Application.Abstractions.Persistence;
using TrigunAeroOS.Application.Security;
using TrigunAeroOS.Domain.Audit;
using TrigunAeroOS.Domain.Security;

namespace TrigunAeroOS.Application.Maintenance;

/// <summary>Backup and restore behind permissions and audit (SEC-004, SEC-007).</summary>
public sealed class DatabaseAdministrationService(
    IDatabaseMaintenance maintenance,
    IUnitOfWorkFactory unitOfWorkFactory,
    AuthorizationService authorization,
    SessionContext sessionContext,
    TimeProvider timeProvider)
{
    public async Task<string> BackupAsync(CancellationToken cancellationToken)
    {
        var actor = await authorization.RequireAsync(Permission.BackupDatabase, cancellationToken).ConfigureAwait(false);
        var path = await maintenance.BackupAsync("manual", cancellationToken).ConfigureAwait(false);

        await using var uow = await unitOfWorkFactory.BeginAsync(cancellationToken).ConfigureAwait(false);
        await uow.AuditEvents.AppendAsync(
            AuditEvent.Create(Guid.NewGuid(), actor.UserId, SecurityEventTypes.BackupCreated, null, null, timeProvider.GetUtcNow(), AuditDetails.Of(("file", Path.GetFileName(path)))),
            cancellationToken).ConfigureAwait(false);
        await uow.CommitAsync(cancellationToken).ConfigureAwait(false);
        return path;
    }

    /// <summary>
    /// Restores a backup. The restored database has its own users and sessions, so everyone is
    /// signed out afterwards and must sign in against the restored accounts.
    /// </summary>
    public async Task RestoreAsync(string backupPath, CancellationToken cancellationToken)
    {
        var actor = await authorization.RequireAsync(Permission.RestoreDatabase, cancellationToken).ConfigureAwait(false);
        await maintenance.RestoreAsync(backupPath, cancellationToken).ConfigureAwait(false);

        var now = timeProvider.GetUtcNow();
        await using var uow = await unitOfWorkFactory.BeginAsync(cancellationToken).ConfigureAwait(false);

        // The acting user may not exist in the restored database, so the name goes in the details instead.
        var actorStillExists = await uow.Users.GetByIdAsync(actor.UserId, cancellationToken).ConfigureAwait(false) is not null;
        foreach (var session in await uow.Sessions.ListOpenAsync(null, cancellationToken).ConfigureAwait(false))
        {
            session.End(SessionEndReason.Revoked, now);
            await uow.Sessions.UpdateAsync(session, cancellationToken).ConfigureAwait(false);
        }

        await uow.AuditEvents.AppendAsync(
            AuditEvent.Create(Guid.NewGuid(), actorStillExists ? actor.UserId : null, SecurityEventTypes.DatabaseRestored, null, null, now,
                AuditDetails.Of(("file", Path.GetFileName(backupPath)), ("restoredBy", actor.Username))),
            cancellationToken).ConfigureAwait(false);
        await uow.CommitAsync(cancellationToken).ConfigureAwait(false);
        sessionContext.Set(null);
    }
}

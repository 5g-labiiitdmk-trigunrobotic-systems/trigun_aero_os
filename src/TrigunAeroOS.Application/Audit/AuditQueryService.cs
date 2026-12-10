using TrigunAeroOS.Application.Abstractions.Persistence;
using TrigunAeroOS.Application.Security;
using TrigunAeroOS.Domain.Audit;
using TrigunAeroOS.Domain.Security;

namespace TrigunAeroOS.Application.Audit;

/// <summary>Reads the audit trail. Requires <see cref="Permission.ViewAuditLog"/>.</summary>
public sealed class AuditQueryService(IUnitOfWorkFactory unitOfWorkFactory, AuthorizationService authorization)
{
    public async Task<IReadOnlyList<AuditEvent>> ListAsync(DateTimeOffset fromUtc, DateTimeOffset toUtc, PageRequest page, CancellationToken cancellationToken)
    {
        await authorization.RequireAsync(Permission.ViewAuditLog, cancellationToken).ConfigureAwait(false);
        await using var uow = await unitOfWorkFactory.BeginAsync(cancellationToken).ConfigureAwait(false);
        return await uow.AuditEvents.ListAsync(fromUtc, toUtc, page, cancellationToken).ConfigureAwait(false);
    }

    /// <summary>Filtered audit search: by event-type prefix, user, and entity, within a time range.</summary>
    public async Task<IReadOnlyList<AuditEvent>> SearchAsync(AuditQuery query, PageRequest page, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(query);
        await authorization.RequireAsync(Permission.ViewAuditLog, cancellationToken).ConfigureAwait(false);
        query.Validate();
        await using var uow = await unitOfWorkFactory.BeginAsync(cancellationToken).ConfigureAwait(false);
        return await uow.AuditEvents.SearchAsync(query, page, cancellationToken).ConfigureAwait(false);
    }
}

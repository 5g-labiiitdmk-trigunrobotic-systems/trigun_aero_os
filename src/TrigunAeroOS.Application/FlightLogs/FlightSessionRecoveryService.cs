using TrigunAeroOS.Application.Abstractions.Persistence;
using TrigunAeroOS.Domain.Audit;
using TrigunAeroOS.Domain.FlightSessions;

namespace TrigunAeroOS.Application.FlightLogs;

/// <summary>
/// Startup recovery scan (LOG-004, APP-006). Any session still "Recording" when the application
/// starts cannot be live, because recording only happens inside a running application. Each one is
/// marked Interrupted and an audit event is written in the same transaction.
/// </summary>
public sealed class FlightSessionRecoveryService(IUnitOfWorkFactory unitOfWorkFactory, TimeProvider timeProvider)
{
    public const string InterruptedEventType = "flight_session.interrupted";

    private const int BatchSize = 100;

    /// <summary>Returns the number of sessions marked Interrupted.</summary>
    public async Task<int> MarkInterruptedSessionsAsync(CancellationToken cancellationToken)
    {
        var total = 0;
        while (true)
        {
            await using var uow = await unitOfWorkFactory.BeginAsync(cancellationToken).ConfigureAwait(false);
            var stale = await uow.FlightSessions
                .ListByStatusAsync(FlightSessionStatus.Recording, PageRequest.First(BatchSize), cancellationToken)
                .ConfigureAwait(false);

            if (stale.Count == 0)
            {
                return total;
            }

            var now = timeProvider.GetUtcNow();
            foreach (var session in stale)
            {
                session.MarkInterrupted(now);
                await uow.FlightSessions.UpdateAsync(session, cancellationToken).ConfigureAwait(false);
                await uow.AuditEvents.AppendAsync(
                    AuditEvent.Create(Guid.NewGuid(), userId: null, InterruptedEventType, "flight_session", session.Id.ToString(), now),
                    cancellationToken).ConfigureAwait(false);
            }

            await uow.CommitAsync(cancellationToken).ConfigureAwait(false);
            total += stale.Count;
        }
    }
}

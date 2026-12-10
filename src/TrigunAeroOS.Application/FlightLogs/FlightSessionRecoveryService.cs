using TrigunAeroOS.Application.Abstractions.Persistence;
using TrigunAeroOS.Application.Security;
using TrigunAeroOS.Domain.Audit;
using TrigunAeroOS.Domain.FlightSessions;

namespace TrigunAeroOS.Application.FlightLogs;

/// <summary>
/// Startup recovery scan (LOG-004, APP-006). Any session still "Recording" when the application
/// starts cannot be live, because recording only happens inside a running application. Each one is
/// marked Interrupted, then its committed records are checked: if they are complete it becomes
/// Recovered, otherwise Corrupt. Audit events are written in the same transaction.
/// </summary>
public sealed class FlightSessionRecoveryService(IUnitOfWorkFactory unitOfWorkFactory, TimeProvider timeProvider)
{
    public const string InterruptedEventType = "flight_session.interrupted";

    private const int BatchSize = 100;

    /// <summary>Returns the number of sessions found still recording.</summary>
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
                session.MarkInterrupted(now, "application_exit");
                await uow.AuditEvents.AppendAsync(
                    AuditEvent.Create(Guid.NewGuid(), userId: null, InterruptedEventType, "flight_session", session.Id.ToString(), now),
                    cancellationToken).ConfigureAwait(false);

                // Keep what was committed, but only if it is whole: indexes 0..n-1 with no gaps, and
                // at least as many rows as the last checkpoint recorded (LOG-004, blueprint 7.6).
                var sequence = await uow.FlightRecords.GetSequenceAsync(session.Id, cancellationToken).ConfigureAwait(false);
                var intact = sequence.IsContiguous && sequence.Count >= session.RecordCount;
                if (intact)
                {
                    session.MarkRecovered(sequence.Count);
                }
                else
                {
                    session.MarkCorrupt();
                }

                await uow.FlightSessions.UpdateAsync(session, cancellationToken).ConfigureAwait(false);
                await uow.AuditEvents.AppendAsync(
                    AuditEvent.Create(Guid.NewGuid(), userId: null, intact ? FlightEventTypes.Recovered : FlightEventTypes.Corrupt, "flight_session", session.Id.ToString(), now,
                        AuditDetails.Of(("records", sequence.Count), ("checkpointRecords", session.RecordCount))),
                    cancellationToken).ConfigureAwait(false);
            }

            await uow.CommitAsync(cancellationToken).ConfigureAwait(false);
            total += stale.Count;
        }
    }
}

using TrigunAeroOS.Application.Abstractions.Persistence;
using TrigunAeroOS.Application.FlightLogs;
using TrigunAeroOS.Domain.FlightSessions;
using static TrigunAeroOS.Infrastructure.Tests.Persistence.TestDatabase;

namespace TrigunAeroOS.Infrastructure.Tests.Persistence;

public sealed class FlightSessionRecoveryTests
{
    private static readonly CancellationToken Ct = CancellationToken.None;

    private sealed class FixedTime(DateTimeOffset now) : TimeProvider
    {
        public override DateTimeOffset GetUtcNow() => now;
    }

    [Fact]
    public async Task Sessions_left_recording_are_interrupted_then_checked_and_recovered_with_audit_events()
    {
        await using var db = await TestDatabase.CreateAsync();
        var user = await Seed.UserAsync(db);
        var vehicle = await Seed.VehicleAsync(db);

        var completed = FlightSession.Start(Guid.NewGuid(), vehicle.Id, user.Id, FlightSessionSource.Live, T0);
        completed.Complete(T0.AddMinutes(5));
        var stale = Enumerable.Range(0, 3)
            .Select(i => FlightSession.Start(Guid.NewGuid(), vehicle.Id, user.Id, FlightSessionSource.Simulator, T0.AddMinutes(i)))
            .ToList();

        await using (var uow = await db.UnitOfWork.BeginAsync(Ct))
        {
            await uow.FlightSessions.AddAsync(completed, Ct);
            foreach (var s in stale)
            {
                await uow.FlightSessions.AddAsync(s, Ct);
            }

            await uow.CommitAsync(Ct);
        }

        var now = T0.AddHours(2);
        var service = new FlightSessionRecoveryService(db.UnitOfWork, new FixedTime(now));

        Assert.Equal(3, await service.MarkInterruptedSessionsAsync(Ct));
        Assert.Equal(0, await service.MarkInterruptedSessionsAsync(Ct));

        // Phase 5: after being marked Interrupted, each session's records are checked. These have
        // none, which is a complete (empty) record, so they end up Recovered with the end time set.
        var recovered = await Seed.ReadAsync(db, u => u.FlightSessions.ListByStatusAsync(FlightSessionStatus.Recovered, PageRequest.First(), Ct));
        Assert.Equal(stale.Select(s => s.Id).Order(), recovered.Select(s => s.Id).Order());
        Assert.All(recovered, s => Assert.Equal(now, s.EndedAtUtc));
        Assert.All(recovered, s => Assert.Equal("application_exit", s.EndReason));

        var untouched = await Seed.ReadAsync(db, u => u.FlightSessions.GetByIdAsync(completed.Id, Ct));
        Assert.Equal(FlightSessionStatus.Completed, untouched!.Status);

        var audit = await Seed.ReadAsync(db, u => u.AuditEvents.ListAsync(now, now.AddSeconds(1), PageRequest.First(), Ct));
        Assert.Equal(6, audit.Count);
        Assert.Equal(3, audit.Count(a => a.EventType == FlightSessionRecoveryService.InterruptedEventType));
        Assert.Equal(3, audit.Count(a => a.EventType == FlightEventTypes.Recovered));
    }
}

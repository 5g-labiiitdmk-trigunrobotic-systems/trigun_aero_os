using Microsoft.Data.Sqlite;
using TrigunAeroOS.Application.Abstractions.Persistence;
using TrigunAeroOS.Application.Abstractions.Telemetry;
using TrigunAeroOS.Application.FlightLogs;
using TrigunAeroOS.Application.Security;
using TrigunAeroOS.Domain.FlightSessions;
using TrigunAeroOS.Domain.Telemetry;
using TrigunAeroOS.Domain.Users;
using TrigunAeroOS.Infrastructure.Persistence.Sqlite;
using TrigunAeroOS.Infrastructure.Telemetry.Transports;
using TrigunAeroOS.Infrastructure.Tests.Persistence;
using static TrigunAeroOS.Infrastructure.Tests.FlightLogs.FlightRig;

namespace TrigunAeroOS.Infrastructure.Tests.FlightLogs;

/// <summary>Blueprint 13.3 "Flight recording" scenarios.</summary>
public sealed class FlightRecorderTests
{
    [Fact]
    public async Task Start_and_stop_records_every_written_sample_with_a_contiguous_index()
    {
        await using var rig = await FlightRig.CreateAsync();
        var id = await rig.RecordAsync(100);

        var session = await rig.History.GetAsync(id, Ct);
        Assert.Equal(FlightSessionStatus.Completed, session!.Status);
        Assert.True(session.RecordCount >= 100);
        Assert.Equal(0, session.DroppedRecordCount);
        Assert.False(session.HasGaps);

        var sequence = await Seed.ReadAsync(rig.Harness.Db, u => u.FlightRecords.GetSequenceAsync(id, Ct));
        Assert.True(sequence.IsContiguous);
        Assert.Equal(session.RecordCount, sequence.Count);

        var records = await rig.History.ReadRecordsAsync(id, 0, 50, Ct);
        Assert.Equal(Enumerable.Range(0, 50).Select(i => (long)i), records.Select(r => r.Index));
        Assert.All(records, r => Assert.Equal("trigun-sim/1", r.Sample.ProtocolId));

        var audit = await Seed.ReadAsync(rig.Harness.Db, u => u.AuditEvents.SearchAsync(new AuditQuery(DateTimeOffset.MinValue.AddYears(1), DateTimeOffset.MaxValue.AddYears(-1)) { EventTypePrefix = "flight_session.recording_" }, PageRequest.First(), Ct));
        Assert.Equal([FlightEventTypes.RecordingStarted, FlightEventTypes.RecordingStopped], audit.Select(a => a.EventType));
    }

    [Fact]
    public async Task Invalid_fields_are_recorded_as_missing_and_listed_never_as_values()
    {
        await using var rig = await FlightRig.CreateAsync(simulator: new SimulatorOptions { TickInterval = TimeSpan.FromMilliseconds(2), InjectFaults = true });
        var id = await rig.RecordAsync(200);

        var records = await rig.History.ReadRecordsAsync(id, 0, 5_000, Ct);
        var rejected = records.Where(r => r.Sample.RejectedFields.Contains(TelemetryField.Heading)).ToList();
        Assert.NotEmpty(rejected);
        Assert.All(rejected, r => Assert.Null(r.Sample.HeadingDegrees));
        Assert.All(records, r => Assert.True(r.Sample.HeadingDegrees is null or (>= 0 and <= 360)));

        var summary = await rig.History.GetSummaryAsync(id, Ct);
        Assert.True(summary.RecordsWithRejectedFields > 0);
    }

    [Fact]
    public async Task Only_one_recording_runs_at_a_time()
    {
        await using var rig = await FlightRig.CreateAsync();
        await rig.Recorder.StartAsync(rig.VehicleId, FlightSessionSource.Simulator, Ct);
        await Assert.ThrowsAsync<InvalidOperationException>(() => rig.Recorder.StartAsync(rig.VehicleId, FlightSessionSource.Simulator, Ct));
        await rig.Recorder.StopAsync(Ct);
    }

    [Fact]
    public async Task Unknown_vehicle_is_refused_and_viewers_cannot_record()
    {
        await using var rig = await FlightRig.CreateAsync();
        var missing = await Assert.ThrowsAsync<PersistenceException>(() => rig.Recorder.StartAsync(Guid.NewGuid(), FlightSessionSource.Simulator, Ct));
        Assert.Equal(PersistenceErrorKind.NotFound, missing.Kind);

        var (_, viewer) = await rig.Harness.CreateReadyUserAsync("viewer1", UserRole.Viewer, "viewer passphrase 1");
        var recorder = new FlightRecorder(rig.Telemetry, viewer.Authorization, rig.Harness.Db.UnitOfWork, Microsoft.Extensions.Options.Options.Create(rig.Settings), TimeProvider.System, Microsoft.Extensions.Logging.Abstractions.NullLogger<FlightRecorder>.Instance);
        await Assert.ThrowsAsync<AuthorizationDeniedException>(() => recorder.StartAsync(rig.VehicleId, FlightSessionSource.Simulator, Ct));
    }

    [Fact]
    public async Task A_slow_disk_never_blocks_receiving_and_overflow_is_counted_and_marked()
    {
        await using var rig = await FlightRig.CreateAsync(s =>
        {
            s.Recording.QueueCapacity = 64;
            s.Recording.BatchSize = 16;
        });
        rig.Faults.BeforeAppend = _ => Task.Delay(100); // a very slow disk

        var id = await rig.RecordAsync(48);

        var session = await rig.History.GetAsync(id, Ct);
        Assert.Equal(FlightSessionStatus.Completed, session!.Status);
        Assert.True(session.DroppedRecordCount > 0, "overflow must be counted");
        Assert.True(session.HasGaps);
        Assert.True(rig.Telemetry.Diagnostics.Read().Samples > session.RecordCount, "the receive loop kept running");
        var sequence = await Seed.ReadAsync(rig.Harness.Db, u => u.FlightRecords.GetSequenceAsync(id, Ct));
        Assert.True(sequence.IsContiguous, "what was written has no holes");
    }

    [Fact]
    public async Task Disk_full_stops_recording_keeps_what_was_written_and_marks_the_session()
    {
        // Batches end early when the flush interval passes. On a busy CI runner the simulator can
        // produce fewer than 10 samples in the default 1 s, so the three batches that succeed
        // were not always full (24 instead of 30, seen on Windows CI 2026-12-17). A long flush
        // interval makes every batch exactly BatchSize, which is what the counts below rely on.
        await using var rig = await FlightRig.CreateAsync(s =>
        {
            s.Recording.BatchSize = 10;
            s.Recording.FlushIntervalMilliseconds = 60_000;
        });
        rig.Faults.BeforeAppend = n => n > 3 ? throw new PersistenceException(PersistenceErrorKind.StorageFull, "full") : Task.CompletedTask;

        await rig.Telemetry.ConnectAsync(new TransportProfile(TransportKind.Simulator), Ct);
        var id = await rig.Recorder.StartAsync(rig.VehicleId, FlightSessionSource.Simulator, Ct);
        await Wait.UntilAsync(() => rig.Recorder.Status.State == RecorderState.Failed);

        Assert.Contains("disk is full", rig.Recorder.Status.LastError, StringComparison.Ordinal);
        var session = await rig.History.GetAsync(id, Ct);
        Assert.Equal(FlightSessionStatus.Interrupted, session!.Status);
        Assert.Equal(FlightRecorder.StorageFullReason, session.EndReason);
        Assert.Equal(30, session.RecordCount);
        Assert.True(session.DroppedRecordCount >= 10);
        Assert.Equal(30, (await Seed.ReadAsync(rig.Harness.Db, u => u.FlightRecords.GetSequenceAsync(id, Ct))).Count);

        // Stop still works and leaves the session as it is; a new recording can start.
        await rig.Recorder.StopAsync(Ct);
        Assert.Equal(FlightSessionStatus.Interrupted, (await rig.History.GetAsync(id, Ct))!.Status);
        rig.Faults.BeforeAppend = null;
        await rig.Recorder.StartAsync(rig.VehicleId, FlightSessionSource.Simulator, Ct);
        await rig.Recorder.StopAsync(Ct);
    }

    [Fact]
    public async Task Database_busy_is_retried_without_losing_data()
    {
        // 50 Hz telemetry: small batches with fsync on every commit must keep up, even on a slow CI
        // disk, so any loss here would come from the retries, which is what this test checks.
        // The stop flush gets a generous time limit: on a heavily loaded CI disk the backlog can
        // take longer than the default 10 s to write, and records lost to that limit are counted
        // as dropped too, which is not what this test is about (seen on Windows CI, 2026-12-16).
        await using var rig = await FlightRig.CreateAsync(
            s =>
            {
                s.Recording.BatchSize = 10;
                s.Recording.StopFlushTimeoutSeconds = 120;
            },
            new SimulatorOptions { TickInterval = TimeSpan.FromMilliseconds(20) });
        rig.Faults.BeforeAppend = n => n is 2 or 3 ? throw new PersistenceException(PersistenceErrorKind.Busy, "busy") : Task.CompletedTask;

        var id = await rig.RecordAsync(60);

        Assert.True(rig.Recorder.Status.BusyRetries >= 2);
        var session = await rig.History.GetAsync(id, Ct);
        Assert.Equal(FlightSessionStatus.Completed, session!.Status);
        Assert.Equal(0, session.DroppedRecordCount);
    }

    [Fact]
    public async Task Sqlite_full_error_is_reported_as_storage_full()
    {
        await using var db = await TestDatabase.CreateAsync();
        await using var connection = await db.ConnectionFactory.OpenAsync(Ct);
        await using var command = connection.CreateCommand();
        command.CommandText = "CREATE TABLE fill_test (v BLOB) STRICT;";
        await command.ExecuteNonQueryAsync(Ct);
        // SQLite clamps max_page_count to the current size, so the next insert cannot grow the file.
        command.CommandText = "PRAGMA max_page_count = 1;";
        _ = await command.ExecuteScalarAsync(Ct);
        command.CommandText = "INSERT INTO fill_test VALUES (zeroblob(1000000));";
        var ex = await Assert.ThrowsAsync<SqliteException>(() => command.ExecuteNonQueryAsync());
        Assert.Equal(PersistenceErrorKind.StorageFull, SqliteErrors.Translate(ex).Kind);
    }

    [Fact]
    public async Task After_a_crash_complete_records_are_recovered()
    {
        await using var rig = await FlightRig.CreateAsync();
        var t0 = TestDatabase.T0;
        var id = await rig.SeedSessionAsync(Enumerable.Range(0, 25).Select(i => Sample(t0.AddMilliseconds(100 * i))), FlightSessionStatus.Recording, checkpoint: 20);

        await new FlightSessionRecoveryService(rig.Harness.Db.UnitOfWork, rig.Harness.Clock).MarkInterruptedSessionsAsync(Ct);

        var session = await rig.History.GetAsync(id, Ct);
        Assert.Equal(FlightSessionStatus.Recovered, session!.Status);
        Assert.Equal(25, session.RecordCount); // rows committed after the last checkpoint are kept too
    }

    [Theory]
    [InlineData(new long[] { 0, 1, 3 }, 3L)] // a hole in the sequence
    [InlineData(new long[] { 0, 1, 2 }, 5L)] // fewer rows than the last checkpoint promised
    public async Task After_a_crash_damaged_records_mark_the_session_corrupt(long[] indexes, long checkpoint)
    {
        await using var rig = await FlightRig.CreateAsync();
        var t0 = TestDatabase.T0;
        var id = await rig.SeedSessionAsync(indexes.Select(i => Sample(t0.AddSeconds(i))), FlightSessionStatus.Recording, indexes, checkpoint);

        await new FlightSessionRecoveryService(rig.Harness.Db.UnitOfWork, rig.Harness.Clock).MarkInterruptedSessionsAsync(Ct);

        Assert.Equal(FlightSessionStatus.Corrupt, (await rig.History.GetAsync(id, Ct))!.Status);
    }

    [Fact]
    public async Task Database_refuses_impossible_recorded_values()
    {
        await using var rig = await FlightRig.CreateAsync();
        var id = await rig.SeedSessionAsync([Sample(TestDatabase.T0)]);
        await Assert.ThrowsAnyAsync<SqliteException>(() => rig.Harness.Db.ExecuteRawAsync($"UPDATE telemetry_records SET latitude = 95 WHERE session_id = '{id}';"));
        await Assert.ThrowsAnyAsync<SqliteException>(() => rig.Harness.Db.ExecuteRawAsync($"UPDATE telemetry_records SET longitude = NULL WHERE session_id = '{id}';"));
    }
}

using TrigunAeroOS.Application.Abstractions.Persistence;
using TrigunAeroOS.Application.Abstractions.Telemetry;
using TrigunAeroOS.Application.FlightLogs;
using TrigunAeroOS.Domain.Connections;
using TrigunAeroOS.Domain.FlightSessions;
using TrigunAeroOS.Infrastructure.Telemetry.Transports;
using TrigunAeroOS.Infrastructure.Tests.FlightLogs;
using TrigunAeroOS.Infrastructure.Tests.Persistence;
using Xunit.Abstractions;
using static TrigunAeroOS.Infrastructure.Tests.FlightLogs.FlightRig;

namespace TrigunAeroOS.Infrastructure.Tests.Performance;

/// <summary>
/// Phase 8 "test storage pressure" on a real, genuinely full file system rather than an injected
/// fault. TRIGUN_SMALL_DISK_DIR must name a folder on a small, otherwise empty volume (for
/// example a 16 MB tmpfs or RAM disk); without it the test reports that it did not run. The
/// injected-fault versions of these checks run everywhere (FlightRecorderTests).
/// </summary>
[Collection(RunAlone.Name)]
public sealed class StoragePressureTests(ITestOutputHelper output)
{
    private static readonly string? SmallDisk = Environment.GetEnvironmentVariable("TRIGUN_SMALL_DISK_DIR");

    [Fact]
    [Trait("Category", "StoragePressure")]
    public async Task A_full_disk_stops_recording_cleanly_and_everything_recovers_once_space_is_freed()
    {
        if (string.IsNullOrWhiteSpace(SmallDisk))
        {
            output.WriteLine("Not run: set TRIGUN_SMALL_DISK_DIR to a folder on a small, empty volume.");
            return;
        }

        var filler = Path.Combine(SmallDisk, "filler-" + Guid.NewGuid().ToString("N") + ".bin");
        await using var rig = await FlightRig.CreateAsync(s => s.Recording.BatchSize = 20, new SimulatorOptions { TickInterval = TimeSpan.FromMilliseconds(5) }, SmallDisk);
        try
        {
            // A completed flight from before the disk filled up, which must stay readable and exportable.
            var earlier = await rig.RecordAsync(100);

            Assert.Equal(ConnectionState.Connected, await rig.Telemetry.ConnectAsync(new TransportProfile(TransportKind.Simulator), Ct));
            var id = await rig.Recorder.StartAsync(rig.VehicleId, FlightSessionSource.Simulator, Ct);
            await Wait.UntilAsync(() => rig.Recorder.Status.RecordsWritten >= 100);

            var filled = FillDisk(filler);
            output.WriteLine($"Filled the volume with {filled / 1024} KB.");
            await Wait.UntilAsync(() => rig.Recorder.Status.State == RecorderState.Failed, seconds: 60);
            output.WriteLine($"Recorder: {rig.Recorder.Status.State}, {rig.Recorder.Status.RecordsWritten} written, {rig.Recorder.Status.RecordsDropped} dropped, \"{rig.Recorder.Status.LastError}\"");
            Assert.Contains("disk is full", rig.Recorder.Status.LastError, StringComparison.Ordinal);

            // Stop and disconnect still work while the disk is full.
            await rig.Recorder.StopAsync(Ct);
            await rig.Telemetry.DisconnectAsync(Ct);

            // Reading still works on a full disk.
            var history = await rig.History.SearchAsync(new FlightSessionQuery(), PageRequest.First(), Ct);
            Assert.Contains(history, s => s.Id == earlier);

            // An export or backup that cannot be completed fails and leaves nothing half-written behind.
            await Assert.ThrowsAnyAsync<Exception>(() => rig.Export.ExportAsync(earlier, FlightExportFormat.Csv, Ct));
            Assert.Empty(Directory.GetFiles(rig.Harness.Db.Paths.FlightExports));
            await Assert.ThrowsAnyAsync<Exception>(() => rig.Harness.Db.Maintenance.BackupAsync("full disk", Ct));
            Assert.Empty(Directory.Exists(rig.Harness.Db.Paths.Backups) ? Directory.GetFiles(rig.Harness.Db.Paths.Backups) : []);

            // Free the space, restart as after a crash, and check what was kept.
            File.Delete(filler);
            rig.Harness.Db.Reopen();
            Assert.True(await rig.Harness.Db.Maintenance.CheckIntegrityAsync(Ct));
            await new FlightSessionRecoveryService(rig.Harness.Db.UnitOfWork, rig.Harness.Clock).MarkInterruptedSessionsAsync(Ct);
            var session = (await rig.History.GetAsync(id, Ct))!;
            var stored = await Seed.ReadAsync(rig.Harness.Db, u => u.FlightRecords.GetSequenceAsync(id, Ct));
            output.WriteLine($"After restart: session {session.Status} ({session.EndReason}), {session.RecordCount} records counted, {stored.Count} stored, contiguous {stored.IsContiguous}");
            // With no space even for the status update, the session is still "Recording" in the
            // database until the recovery scan marks it; either way no committed record is lost.
            Assert.Contains(session.Status, new[] { FlightSessionStatus.Interrupted, FlightSessionStatus.Recovered });
            Assert.True(stored.IsContiguous);
            Assert.Equal(session.RecordCount, stored.Count);

            var export = await rig.NewExport(rig.Harness.Desk).ExportAsync(earlier, FlightExportFormat.Csv, Ct);
            Assert.True((await rig.Export.VerifyAsync(export.FileName, Ct)).IsVerified);
            Assert.True(File.Exists(await rig.Harness.Db.Maintenance.BackupAsync("after freeing space", Ct)));
        }
        finally
        {
            File.Delete(filler);
        }
    }

    /// <summary>Writes until the volume refuses more data, then returns the number of bytes written.</summary>
    private static long FillDisk(string path)
    {
        var block = new byte[64 * 1024];
        long written = 0;
        using var stream = new FileStream(path, FileMode.CreateNew, FileAccess.Write, FileShare.None, bufferSize: 0, FileOptions.WriteThrough);
        try
        {
            while (true)
            {
                stream.Write(block);
                written += block.Length;
            }
        }
        catch (IOException)
        {
            // The volume is full. Top up with small writes so not even a page is left.
            var small = new byte[512];
            try
            {
                while (true)
                {
                    stream.Write(small);
                    written += small.Length;
                }
            }
            catch (IOException)
            {
                // Completely full now.
            }
        }

        return written;
    }
}

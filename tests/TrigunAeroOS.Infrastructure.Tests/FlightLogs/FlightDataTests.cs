using System.Text;
using TrigunAeroOS.Application.Abstractions.Persistence;
using TrigunAeroOS.Application.FlightLogs;
using TrigunAeroOS.Application.Security;
using TrigunAeroOS.Domain.FlightSessions;
using TrigunAeroOS.Domain.Media;
using TrigunAeroOS.Domain.Telemetry;
using TrigunAeroOS.Domain.Users;
using TrigunAeroOS.Infrastructure.Tests.Persistence;
using static TrigunAeroOS.Infrastructure.Tests.FlightLogs.FlightRig;

namespace TrigunAeroOS.Infrastructure.Tests.FlightLogs;

/// <summary>Blueprint 13.3 "Historical data", "Export" and media scenarios.</summary>
public sealed class FlightDataTests
{
    private static readonly DateTimeOffset T0 = TestDatabase.T0;

    private static IEnumerable<TelemetrySample> Track(int count) =>
        Enumerable.Range(0, count).Select(i => Sample(T0.AddMilliseconds(200 * i), T0.AddMilliseconds(200 * i - 5), lat: 10 + (i * 0.0001), lon: 20 - (i * 0.0001)) with
        {
            Sequence = i,
            AltitudeRelativeMeters = 30 + i,
            HeadingDegrees = i % 360,
            BatteryVoltage = 16.8 - (i % 200 * 0.01),
            BatteryRemainingPercent = 100 - (i % 200 * 0.5),
        });

    private static async Task<IReadOnlyList<FlightRecord>> AllRecordsAsync(FlightRig rig, Guid id) =>
        await Seed.ReadAsync(rig.Harness.Db, u => u.FlightRecords.ReadAsync(id, 0, 10_000, Ct));

    /// <summary>Records compare lists by reference, so compare the rejected-field list by content.</summary>
    private static (FlightRecord Record, string Rejected) Comparable(FlightRecord r) =>
        (r with { Sample = r.Sample with { RejectedFields = [] } }, string.Join(',', r.Sample.RejectedFields));

    [Theory]
    [InlineData(FlightExportFormat.Csv)]
    [InlineData(FlightExportFormat.Native)]
    public async Task An_export_reads_back_to_exactly_the_stored_records(FlightExportFormat format)
    {
        await using var rig = await FlightRig.CreateAsync();
        var rejected = Sample(T0.AddSeconds(100)).WithoutFields([TelemetryField.Position]);
        var id = await rig.SeedSessionAsync([.. Track(2_345), rejected]);

        var result = await rig.Export.ExportAsync(id, format, Ct);

        Assert.Equal(2_346, result.RecordCount);
        Assert.Matches("^flight-[0-9a-f]{32}-20261204T100000Z(\\.csv|\\.trigun-flight\\.jsonl)$", result.FileName);
        var path = Path.Combine(rig.Harness.Db.Paths.FlightExports, result.FileName);
        using var reader = new StreamReader(path, Encoding.UTF8);
        IReadOnlyList<FlightRecord> read;
        if (format == FlightExportFormat.Csv)
        {
            var (records, errors) = FlightFileFormat.ReadCsv(reader, id);
            Assert.Empty(errors);
            read = records;
        }
        else
        {
            var (header, records, errors) = FlightFileFormat.ReadNative(reader);
            Assert.Empty(errors);
            Assert.Equal(id, header!.SessionId);
            Assert.Equal(rig.VehicleId, header.VehicleId);
            Assert.Equal(2_346, header.RecordCount);
            Assert.Equal("Completed", header.Status);
            read = records;
        }

        Assert.Equal((await AllRecordsAsync(rig, id)).Select(Comparable), read.Select(Comparable));
        Assert.Equal([TelemetryField.Position], read[^1].Sample.RejectedFields);
    }

    [Fact]
    public async Task An_export_has_a_checksum_file_that_detects_tampering()
    {
        await using var rig = await FlightRig.CreateAsync();
        var id = await rig.SeedSessionAsync(Track(20));
        var result = await rig.Export.ExportAsync(id, FlightExportFormat.Native, Ct);
        var dir = rig.Harness.Db.Paths.FlightExports;

        var sidecar = await File.ReadAllTextAsync(Path.Combine(dir, result.ChecksumFileName));
        Assert.Equal($"{result.Sha256}  {result.FileName}\n", sidecar);
        Assert.Equal(ExportVerificationOutcome.Verified, (await rig.Export.VerifyAsync(result.FileName, Ct)).Outcome);

        await File.AppendAllTextAsync(Path.Combine(dir, result.FileName), "{}\n");
        var tampered = await rig.Export.VerifyAsync(result.FileName, Ct);
        Assert.Equal(ExportVerificationOutcome.Mismatch, tampered.Outcome);
        Assert.Equal(result.Sha256, tampered.ExpectedSha256);
        Assert.NotEqual(result.Sha256, tampered.ActualSha256);

        await File.WriteAllTextAsync(Path.Combine(dir, result.ChecksumFileName), "not a checksum\n");
        Assert.Equal(ExportVerificationOutcome.ChecksumFileMalformed, (await rig.Export.VerifyAsync(result.FileName, Ct)).Outcome);

        File.Delete(Path.Combine(dir, result.ChecksumFileName));
        Assert.Equal(ExportVerificationOutcome.ChecksumFileMissing, (await rig.Export.VerifyAsync(result.FileName, Ct)).Outcome);
        Assert.Equal(ExportVerificationOutcome.FileMissing, (await rig.Export.VerifyAsync("flight-missing.csv", Ct)).Outcome);
    }

    [Theory]
    [InlineData("../app.db")]
    [InlineData("..\\app.db")]
    [InlineData("/etc/passwd")]
    [InlineData("C:\\Windows\\win.ini")]
    [InlineData("sub/../../x.csv")]
    public async Task Verification_never_reads_outside_the_exports_folder(string name)
    {
        await using var rig = await FlightRig.CreateAsync();
        await Assert.ThrowsAsync<ArgumentException>(() => rig.Export.VerifyAsync(name, Ct));
    }

    [Fact]
    public async Task Two_exports_of_one_session_do_not_overwrite_each_other()
    {
        await using var rig = await FlightRig.CreateAsync();
        var id = await rig.SeedSessionAsync(Track(5));
        var first = await rig.Export.ExportAsync(id, FlightExportFormat.Csv, Ct);

        await Assert.ThrowsAsync<IOException>(() => rig.Export.ExportAsync(id, FlightExportFormat.Csv, Ct));
        Assert.Equal(ExportVerificationOutcome.Verified, (await rig.Export.VerifyAsync(first.FileName, Ct)).Outcome);

        rig.Harness.Clock.Advance(TimeSpan.FromSeconds(1));
        var second = await rig.Export.ExportAsync(id, FlightExportFormat.Csv, Ct);
        Assert.NotEqual(first.FileName, second.FileName);
        Assert.Equal(first.Sha256, second.Sha256);
    }

    [Fact]
    public async Task Csv_cells_that_a_spreadsheet_would_run_as_formulas_are_escaped_and_read_back()
    {
        var record = new FlightRecord(Guid.NewGuid(), 0, Sample(T0) with { SourceId = "=HYPERLINK(\"x\")", ProtocolId = "@sum" });

        var line = FlightFileFormat.CsvLine(record);

        Assert.DoesNotContain(",=", line, StringComparison.Ordinal);
        Assert.DoesNotContain(",@", line, StringComparison.Ordinal);
        using var reader = new StringReader(FlightFileFormat.CsvHeader + "\n" + line + "\n");
        var (records, errors) = FlightFileFormat.ReadCsv(reader, record.SessionId);
        Assert.Empty(errors);
        Assert.Equal(record, Assert.Single(records));
    }

    [Fact]
    public async Task A_session_still_recording_cannot_be_exported_or_replayed()
    {
        await using var rig = await FlightRig.CreateAsync();
        var id = await rig.SeedSessionAsync(Track(5), FlightSessionStatus.Recording);

        await Assert.ThrowsAsync<InvalidOperationException>(() => rig.Export.ExportAsync(id, FlightExportFormat.Csv, Ct));
        await Assert.ThrowsAsync<InvalidOperationException>(() => rig.Replay.OpenAsync(id, Ct));
    }

    [Fact]
    public async Task Analysts_may_export_and_viewers_may_not()
    {
        await using var rig = await FlightRig.CreateAsync();
        var id = await rig.SeedSessionAsync(Track(5));
        var (_, analyst) = await rig.Harness.CreateReadyUserAsync("analyst", UserRole.Analyst, "analyst passphrase 1");
        var (_, viewer) = await rig.Harness.CreateReadyUserAsync("viewer", UserRole.Viewer, "viewer passphrase 1");

        var exported = await rig.NewExport(analyst).ExportAsync(id, FlightExportFormat.Csv, Ct);
        Assert.Equal(5, exported.RecordCount);

        await Assert.ThrowsAsync<AuthorizationDeniedException>(() => rig.NewExport(viewer).ExportAsync(id, FlightExportFormat.Csv, Ct));
        Assert.Equal(5, (await rig.NewHistory(viewer).ReadRecordsAsync(id, 0, 10, Ct)).Count);
        await Assert.ThrowsAsync<AuthorizationDeniedException>(() => rig.NewHistory(viewer).AttachMediaAsync(id, MediaType.Image, "a.png", Ct));
    }

    [Fact]
    public async Task Exports_and_their_verification_are_audited()
    {
        await using var rig = await FlightRig.CreateAsync();
        var id = await rig.SeedSessionAsync(Track(5));
        var result = await rig.Export.ExportAsync(id, FlightExportFormat.Native, Ct);
        await rig.Export.VerifyAsync(result.FileName, Ct);

        var events = await rig.Harness.Desk.Audit.SearchAsync(new AuditQuery(T0.AddDays(-1), T0.AddDays(1)) { EventTypePrefix = "flight_session.export" }, PageRequest.First(), Ct);
        Assert.Equal([FlightEventTypes.ExportVerified, FlightEventTypes.Exported], events.Select(e => e.EventType).Order(StringComparer.Ordinal));
        Assert.Contains(result.Sha256, events.Single(e => e.EventType == FlightEventTypes.Exported).DetailsJson, StringComparison.Ordinal);
    }

    [Fact]
    public async Task The_summary_is_computed_from_the_stored_records()
    {
        await using var rig = await FlightRig.CreateAsync();
        var rejected = Sample(T0.AddSeconds(30)).WithoutFields([TelemetryField.Position]);
        var id = await rig.SeedSessionAsync([.. Track(100), rejected]);

        var summary = await rig.History.GetSummaryAsync(id, Ct);

        Assert.Equal(101, summary.RecordCount);
        Assert.Equal(100, summary.PositionCount);
        Assert.Equal(T0, summary.FirstReceivedAtUtc);
        Assert.Equal(TimeSpan.FromSeconds(30), summary.Duration);
        Assert.Equal(10, summary.MinLatitude!.Value, 9);
        Assert.Equal(10.0099, summary.MaxLatitude!.Value, 9);
        Assert.Equal(19.9901, summary.MinLongitude!.Value, 9);
        Assert.Equal(129, summary.MaxAltitudeRelativeMeters);
        Assert.Equal(50.5, summary.MinBatteryRemainingPercent);
        Assert.Equal(1, summary.RecordsWithRejectedFields);
    }

    [Fact]
    public async Task History_search_filters_by_vehicle_status_and_start_date_and_pages()
    {
        await using var rig = await FlightRig.CreateAsync();
        var other = await rig.Vehicles.CreateAsync("Quad 2", "multirotor", null, null, Ct);
        var ids = new List<Guid>();
        for (var day = 0; day < 5; day++)
        {
            ids.Add(await rig.SeedSessionAsync([Sample(T0.AddDays(day))]));
        }

        var interrupted = await rig.SeedSessionAsync([Sample(T0.AddDays(10))], FlightSessionStatus.Recording);
        await new FlightSessionRecoveryService(rig.Harness.Db.UnitOfWork, rig.Harness.Clock).MarkInterruptedSessionsAsync(Ct);

        var all = await rig.History.SearchAsync(new FlightSessionQuery { VehicleId = rig.VehicleId }, PageRequest.First(), Ct);
        Assert.Equal([interrupted, .. Enumerable.Reverse(ids)], all.Select(s => s.Id));
        Assert.Empty(await rig.History.SearchAsync(new FlightSessionQuery { VehicleId = other }, PageRequest.First(), Ct));

        // The range includes its start and excludes its end, so consecutive ranges never overlap.
        var middle = await rig.History.SearchAsync(new FlightSessionQuery { StartedFromUtc = T0.AddDays(1), StartedToUtc = T0.AddDays(3) }, PageRequest.First(), Ct);
        Assert.Equal([ids[2], ids[1]], middle.Select(s => s.Id));

        var page = await rig.History.SearchAsync(new FlightSessionQuery(), new PageRequest(2, 2), Ct);
        Assert.Equal([ids[3], ids[2]], page.Select(s => s.Id));

        var recovered = await rig.History.SearchAsync(new FlightSessionQuery { Status = FlightSessionStatus.Recovered }, PageRequest.First(), Ct);
        Assert.Equal(interrupted, Assert.Single(recovered).Id);

        await Assert.ThrowsAsync<Domain.Common.DomainValidationException>(() => rig.History.SearchAsync(new FlightSessionQuery { StartedFromUtc = T0, StartedToUtc = T0.AddDays(-1) }, PageRequest.First(), Ct));
    }

    [Fact]
    public async Task Media_is_attached_only_from_inside_the_media_folder()
    {
        await using var rig = await FlightRig.CreateAsync();
        var id = await rig.SeedSessionAsync(Track(3));
        var media = rig.Harness.Db.Paths.Media;
        Directory.CreateDirectory(Path.Combine(media, "day1"));
        await File.WriteAllBytesAsync(Path.Combine(media, "day1", "photo.png"), [1, 2, 3]);

        var ok = await rig.History.AttachMediaAsync(id, MediaType.Image, "day1\\photo.png", Ct);
        Assert.True(ok.Succeeded, ok.Error);
        Assert.Equal("day1/photo.png", ok.Media!.RelativePath);
        Assert.Equal(3, ok.Media.SizeBytes);
        Assert.Equal("039058c6f2c0cb492c533b0a4d14ef77cc0f78abccced5287d84a1a2011cfb81", ok.Media.Sha256);
        Assert.Single(await rig.History.ListMediaAsync(id, Ct));

        foreach (var bad in new[] { "../app.db", "day1/../../x", "/etc/passwd", "C:\\x.png", "day1//photo.png" })
        {
            var refused = await rig.History.AttachMediaAsync(id, MediaType.Image, bad, Ct);
            Assert.False(refused.Succeeded, bad);
        }

        Assert.False((await rig.History.AttachMediaAsync(id, MediaType.Image, "day1/missing.png", Ct)).Succeeded);
        var rejections = await rig.Harness.Desk.Audit.SearchAsync(new AuditQuery(T0.AddDays(-1), T0.AddDays(1)) { EventTypePrefix = FlightEventTypes.MediaRejected }, PageRequest.First(), Ct);
        Assert.Equal(5, rejections.Count);
    }

    [Fact]
    public async Task The_database_refuses_a_media_path_that_climbs_out()
    {
        await using var rig = await FlightRig.CreateAsync();
        var id = await rig.SeedSessionAsync(Track(1));
        await using var connection = await rig.Harness.Db.ConnectionFactory.OpenAsync(Ct);

        async Task InsertAsync(string path)
        {
            await using var command = connection.CreateCommand();
            command.CommandText = "INSERT INTO media_files (id, session_id, media_type, relative_path, size_bytes, sha256, registered_by_user_id, created_at_utc) "
                + "SELECT $id, id, 'Image', $path, 1, $hash, operator_user_id, started_at_utc FROM flight_sessions WHERE id = $session;";
            command.Parameters.AddWithValue("$id", Guid.NewGuid().ToString());
            command.Parameters.AddWithValue("$session", id.ToString());
            command.Parameters.AddWithValue("$path", path);
            command.Parameters.AddWithValue("$hash", new string('a', 64));
            Assert.Equal(1, await command.ExecuteNonQueryAsync(Ct));
        }

        await InsertAsync("day1/ok.png");
        foreach (var bad in new[] { "../escape.png", "a/../../b", "/abs.png", "a\\b.png", "c:x.png" })
        {
            await Assert.ThrowsAsync<Microsoft.Data.Sqlite.SqliteException>(() => InsertAsync(bad));
        }
    }

    [Fact]
    public async Task Audit_search_filters_by_prefix_user_and_entity_and_treats_wildcards_literally()
    {
        await using var rig = await FlightRig.CreateAsync();
        var (analystId, analyst) = await rig.Harness.CreateReadyUserAsync("analyst", UserRole.Analyst, "analyst passphrase 1");
        var id = await rig.SeedSessionAsync(Track(2));
        await rig.NewExport(analyst).ExportAsync(id, FlightExportFormat.Csv, Ct);
        var audit = rig.Harness.Desk.Audit;
        var range = new AuditQuery(T0.AddDays(-1), T0.AddDays(1));

        var byUser = await audit.SearchAsync(range with { UserId = analystId, EventTypePrefix = "flight_session." }, PageRequest.First(), Ct);
        Assert.Equal(FlightEventTypes.Exported, Assert.Single(byUser).EventType);

        var byEntity = await audit.SearchAsync(range with { EntityType = "flight_session", EntityId = id.ToString() }, PageRequest.First(), Ct);
        Assert.Contains(byEntity, e => e.EventType == FlightEventTypes.Exported);

        Assert.Empty(await audit.SearchAsync(range with { EventTypePrefix = "%" }, PageRequest.First(), Ct));
        Assert.Empty(await audit.SearchAsync(range with { EventTypePrefix = "flight_session_" }, PageRequest.First(), Ct));
        await Assert.ThrowsAsync<ArgumentException>(() => audit.SearchAsync(range with { EntityId = new string('x', 65) }, PageRequest.First(), Ct));
        await Assert.ThrowsAsync<AuthorizationDeniedException>(() => analyst.Audit.SearchAsync(range, PageRequest.First(), Ct));
    }
}

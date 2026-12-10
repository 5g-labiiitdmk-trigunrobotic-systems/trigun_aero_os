using System.Globalization;
using System.Text;
using TrigunAeroOS.Application.Abstractions.Files;
using TrigunAeroOS.Application.Abstractions.Persistence;
using TrigunAeroOS.Application.Security;
using TrigunAeroOS.Domain.Audit;
using TrigunAeroOS.Domain.FlightSessions;
using TrigunAeroOS.Domain.Security;

namespace TrigunAeroOS.Application.FlightLogs;

/// <summary>A finished export: the data file and its checksum file, both in Flights\Exports.</summary>
public sealed record FlightExportResult(string FileName, string ChecksumFileName, string Sha256, long SizeBytes, long RecordCount);

public enum ExportVerificationOutcome
{
    /// <summary>The file matches its checksum.</summary>
    Verified,

    /// <summary>The file has changed since it was exported.</summary>
    Mismatch,

    FileMissing,
    ChecksumFileMissing,
    ChecksumFileMalformed,
}

public sealed record ExportVerification(ExportVerificationOutcome Outcome, string? ExpectedSha256, string? ActualSha256)
{
    public bool IsVerified => Outcome == ExportVerificationOutcome.Verified;
}

/// <summary>
/// Exports a session's records to CSV or the native format (LOG-006) and verifies exports later
/// (LOG-008). Records are streamed a page at a time in short read transactions, so an export never
/// holds the whole flight in memory and never blocks the recorder for long. Each export gets a
/// <c>.sha256</c> file in the standard <c>sha256sum</c> layout, computed from the file as written to
/// disk, so it can also be checked with common tools.
/// </summary>
public sealed class FlightExportService(IUnitOfWorkFactory unitOfWorkFactory, AuthorizationService authorization, IManagedFileStore files, TimeProvider timeProvider)
{
    public const string ChecksumExtension = ".sha256";
    private const int PageSize = 2_000;

    public async Task<FlightExportResult> ExportAsync(Guid sessionId, FlightExportFormat format, CancellationToken cancellationToken)
    {
        Domain.Common.Guard.Defined(format, nameof(format));
        var actor = await authorization.RequireAsync(Permission.ExportFlightData, cancellationToken).ConfigureAwait(false);
        var now = timeProvider.GetUtcNow();

        FlightSession session;
        await using (var uow = await unitOfWorkFactory.BeginAsync(cancellationToken).ConfigureAwait(false))
        {
            session = await uow.FlightSessions.GetByIdAsync(sessionId, cancellationToken).ConfigureAwait(false)
                ?? throw new PersistenceException(PersistenceErrorKind.NotFound, "The flight session does not exist.");
        }

        if (session.Status == FlightSessionStatus.Recording)
        {
            throw new InvalidOperationException("Stop the recording before exporting it.");
        }

        var fileName = string.Create(CultureInfo.InvariantCulture, $"flight-{session.Id:N}-{now:yyyyMMdd'T'HHmmss'Z'}{FlightFileFormat.FileExtension(format)}");
        long written = 0;
        await files.WriteAsync(ManagedFolder.FlightExports, fileName, async (stream, ct) =>
        {
            await using var writer = new StreamWriter(stream, new UTF8Encoding(encoderShouldEmitUTF8Identifier: false), leaveOpen: true) { NewLine = "\n" };
            if (format == FlightExportFormat.Csv)
            {
                await writer.WriteLineAsync(FlightFileFormat.CsvHeader.AsMemory(), ct).ConfigureAwait(false);
            }
            else
            {
                var count = await CountAsync(sessionId, ct).ConfigureAwait(false);
                await writer.WriteLineAsync(FlightFileFormat.NativeHeaderLine(new FlightFileHeader
                {
                    SessionId = session.Id,
                    VehicleId = session.VehicleId,
                    Source = session.Source.ToString(),
                    Status = session.Status.ToString(),
                    StartedAtUtc = session.StartedAtUtc,
                    EndedAtUtc = session.EndedAtUtc,
                    RecordCount = count,
                    DroppedRecordCount = session.DroppedRecordCount,
                    EndReason = session.EndReason,
                    ExportedAtUtc = now,
                }).AsMemory(), ct).ConfigureAwait(false);
            }

            long next = 0;
            while (true)
            {
                IReadOnlyList<FlightRecord> page;
                await using (var uow = await unitOfWorkFactory.BeginAsync(ct).ConfigureAwait(false))
                {
                    page = await uow.FlightRecords.ReadAsync(sessionId, next, PageSize, ct).ConfigureAwait(false);
                }

                foreach (var record in page)
                {
                    var line = format == FlightExportFormat.Csv ? FlightFileFormat.CsvLine(record) : FlightFileFormat.NativeRecordLine(record);
                    await writer.WriteLineAsync(line.AsMemory(), ct).ConfigureAwait(false);
                }

                written += page.Count;
                if (page.Count < PageSize)
                {
                    break;
                }

                next = page[^1].Index + 1;
            }

            await writer.FlushAsync(ct).ConfigureAwait(false);
        }, cancellationToken).ConfigureAwait(false);

        // Hash what is actually on disk, not what we meant to write.
        var info = await files.DescribeAsync(ManagedFolder.FlightExports, fileName, cancellationToken).ConfigureAwait(false)
            ?? throw new IOException("The export file disappeared after writing.");
        var checksumName = fileName + ChecksumExtension;
        await files.WriteAsync(ManagedFolder.FlightExports, checksumName, async (stream, ct) =>
        {
            var bytes = Encoding.ASCII.GetBytes($"{info.Sha256}  {fileName}\n");
            await stream.WriteAsync(bytes, ct).ConfigureAwait(false);
        }, cancellationToken).ConfigureAwait(false);

        await using (var uow = await unitOfWorkFactory.BeginAsync(cancellationToken).ConfigureAwait(false))
        {
            await uow.AuditEvents.AppendAsync(
                AuditEvent.Create(Guid.NewGuid(), actor.UserId, FlightEventTypes.Exported, "flight_session", session.Id.ToString(), now,
                    AuditDetails.Of(("format", format.ToString()), ("records", written), ("sha256", info.Sha256))),
                cancellationToken).ConfigureAwait(false);
            await uow.CommitAsync(cancellationToken).ConfigureAwait(false);
        }

        return new FlightExportResult(fileName, checksumName, info.Sha256, info.SizeBytes, written);
    }

    /// <summary>Recomputes an export's SHA-256 and compares it with its checksum file (LOG-008).</summary>
    public async Task<ExportVerification> VerifyAsync(string fileName, CancellationToken cancellationToken)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(fileName);
        var actor = await authorization.RequireAsync(Permission.ViewFlightSessions, cancellationToken).ConfigureAwait(false);
        var result = await VerifyCoreAsync(fileName, cancellationToken).ConfigureAwait(false);

        await using var uow = await unitOfWorkFactory.BeginAsync(cancellationToken).ConfigureAwait(false);
        await uow.AuditEvents.AppendAsync(
            AuditEvent.Create(Guid.NewGuid(), actor.UserId, FlightEventTypes.ExportVerified, "export", null, timeProvider.GetUtcNow(), AuditDetails.Of(("outcome", result.Outcome.ToString()))),
            cancellationToken).ConfigureAwait(false);
        await uow.CommitAsync(cancellationToken).ConfigureAwait(false);
        return result;
    }

    private async Task<ExportVerification> VerifyCoreAsync(string fileName, CancellationToken cancellationToken)
    {
        var info = await files.DescribeAsync(ManagedFolder.FlightExports, fileName, cancellationToken).ConfigureAwait(false);
        if (info is null)
        {
            return new ExportVerification(ExportVerificationOutcome.FileMissing, null, null);
        }

        await using var checksum = files.OpenRead(ManagedFolder.FlightExports, fileName + ChecksumExtension);
        if (checksum is null)
        {
            return new ExportVerification(ExportVerificationOutcome.ChecksumFileMissing, null, info.Sha256);
        }

        // Never read more than one short line from a file that may have been tampered with.
        var buffer = new byte[512];
        var read = await checksum.ReadAtLeastAsync(buffer, buffer.Length, throwOnEndOfStream: false, cancellationToken).ConfigureAwait(false);
        var line = Encoding.ASCII.GetString(buffer, 0, read).TrimEnd('\n', '\r');
        var parts = line.Split("  ", 2, StringSplitOptions.None);
        if (parts.Length != 2 || parts[0].Length != 64 || !parts[0].All(char.IsAsciiHexDigit) || parts[1] != Path.GetFileName(fileName))
        {
            return new ExportVerification(ExportVerificationOutcome.ChecksumFileMalformed, null, info.Sha256);
        }

        var expected = parts[0].ToLowerInvariant();
        return new ExportVerification(
            string.Equals(expected, info.Sha256, StringComparison.Ordinal) ? ExportVerificationOutcome.Verified : ExportVerificationOutcome.Mismatch,
            expected,
            info.Sha256);
    }

    private async Task<long> CountAsync(Guid sessionId, CancellationToken cancellationToken)
    {
        await using var uow = await unitOfWorkFactory.BeginAsync(cancellationToken).ConfigureAwait(false);
        return (await uow.FlightRecords.GetSequenceAsync(sessionId, cancellationToken).ConfigureAwait(false)).Count;
    }
}

using TrigunAeroOS.Application.Abstractions.Files;
using TrigunAeroOS.Application.Abstractions.Persistence;
using TrigunAeroOS.Application.Security;
using TrigunAeroOS.Domain.Audit;
using TrigunAeroOS.Domain.Common;
using TrigunAeroOS.Domain.FlightSessions;
using TrigunAeroOS.Domain.Media;
using TrigunAeroOS.Domain.Security;

namespace TrigunAeroOS.Application.FlightLogs;

/// <summary>Result of linking a media file to a session.</summary>
public sealed record MediaAttachResult(MediaFile? Media, string? Error)
{
    public bool Succeeded => Media is not null;
}

/// <summary>
/// Flight history (LOG-005, LOG-007): filtered and paged session lists, summaries computed in the
/// database, paged access to recorded telemetry for path review, and media linked to sessions
/// (VID-004).
/// </summary>
public sealed class FlightHistoryService(IUnitOfWorkFactory unitOfWorkFactory, AuthorizationService authorization, IManagedFileStore files, TimeProvider timeProvider)
{
    /// <summary>Largest page of records a caller can ask for at once.</summary>
    public const int MaxRecordPage = 5_000;

    public async Task<IReadOnlyList<FlightSession>> SearchAsync(FlightSessionQuery query, PageRequest page, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(query);
        await authorization.RequireAsync(Permission.ViewFlightSessions, cancellationToken).ConfigureAwait(false);
        query.Validate();
        await using var uow = await unitOfWorkFactory.BeginAsync(cancellationToken).ConfigureAwait(false);
        return await uow.FlightSessions.SearchAsync(query, page, cancellationToken).ConfigureAwait(false);
    }

    public async Task<FlightSession?> GetAsync(Guid sessionId, CancellationToken cancellationToken)
    {
        await authorization.RequireAsync(Permission.ViewFlightSessions, cancellationToken).ConfigureAwait(false);
        await using var uow = await unitOfWorkFactory.BeginAsync(cancellationToken).ConfigureAwait(false);
        return await uow.FlightSessions.GetByIdAsync(sessionId, cancellationToken).ConfigureAwait(false);
    }

    public async Task<FlightSessionSummary> GetSummaryAsync(Guid sessionId, CancellationToken cancellationToken)
    {
        await authorization.RequireAsync(Permission.ViewFlightSessions, cancellationToken).ConfigureAwait(false);
        await using var uow = await unitOfWorkFactory.BeginAsync(cancellationToken).ConfigureAwait(false);
        _ = await uow.FlightSessions.GetByIdAsync(sessionId, cancellationToken).ConfigureAwait(false)
            ?? throw new PersistenceException(PersistenceErrorKind.NotFound, "The flight session does not exist.");
        return await uow.FlightRecords.SummarizeAsync(sessionId, cancellationToken).ConfigureAwait(false);
    }

    /// <summary>Records in recorded order, a page at a time, for path and telemetry review.</summary>
    public async Task<IReadOnlyList<FlightRecord>> ReadRecordsAsync(Guid sessionId, long fromIndex, int count, CancellationToken cancellationToken)
    {
        ArgumentOutOfRangeException.ThrowIfNegative(fromIndex);
        ArgumentOutOfRangeException.ThrowIfLessThan(count, 1);
        ArgumentOutOfRangeException.ThrowIfGreaterThan(count, MaxRecordPage);
        await authorization.RequireAsync(Permission.ViewFlightSessions, cancellationToken).ConfigureAwait(false);
        await using var uow = await unitOfWorkFactory.BeginAsync(cancellationToken).ConfigureAwait(false);
        return await uow.FlightRecords.ReadAsync(sessionId, fromIndex, count, cancellationToken).ConfigureAwait(false);
    }

    public async Task<IReadOnlyList<MediaFile>> ListMediaAsync(Guid sessionId, CancellationToken cancellationToken)
    {
        await authorization.RequireAsync(Permission.ViewFlightSessions, cancellationToken).ConfigureAwait(false);
        await using var uow = await unitOfWorkFactory.BeginAsync(cancellationToken).ConfigureAwait(false);
        return await uow.MediaFiles.ListBySessionAsync(sessionId, cancellationToken).ConfigureAwait(false);
    }

    /// <summary>
    /// Links a file already in the Media folder to a session, recording its size and SHA-256.
    /// Paths that would leave the Media folder are refused and the refusal is audited.
    /// </summary>
    public async Task<MediaAttachResult> AttachMediaAsync(Guid sessionId, MediaType mediaType, string relativePath, CancellationToken cancellationToken)
    {
        var actor = await authorization.RequireAsync(Permission.RecordFlightSessions, cancellationToken).ConfigureAwait(false);
        var now = timeProvider.GetUtcNow();
        string path;
        ManagedFileInfo? info;
        try
        {
            path = MediaFile.CheckRelativePath(relativePath);
            info = await files.DescribeAsync(ManagedFolder.Media, path, cancellationToken).ConfigureAwait(false);
        }
        catch (Exception ex) when (ex is DomainValidationException or ArgumentException)
        {
            await AuditRejectionAsync(actor.UserId, sessionId, now, cancellationToken).ConfigureAwait(false);
            return new MediaAttachResult(null, "Media paths must be relative to the Media folder and may not leave it.");
        }

        if (info is null)
        {
            return new MediaAttachResult(null, "The file was not found in the Media folder.");
        }

        await using var uow = await unitOfWorkFactory.BeginAsync(cancellationToken).ConfigureAwait(false);
        _ = await uow.FlightSessions.GetByIdAsync(sessionId, cancellationToken).ConfigureAwait(false)
            ?? throw new PersistenceException(PersistenceErrorKind.NotFound, "The flight session does not exist.");
        var media = MediaFile.Create(Guid.NewGuid(), sessionId, mediaType, info.RelativePath, info.SizeBytes, info.Sha256, actor.UserId, now);
        await uow.MediaFiles.AddAsync(media, cancellationToken).ConfigureAwait(false);
        await uow.AuditEvents.AppendAsync(
            AuditEvent.Create(Guid.NewGuid(), actor.UserId, FlightEventTypes.MediaAttached, "flight_session", sessionId.ToString(), now, AuditDetails.Of(("mediaId", media.Id), ("type", mediaType.ToString()))),
            cancellationToken).ConfigureAwait(false);
        await uow.CommitAsync(cancellationToken).ConfigureAwait(false);
        return new MediaAttachResult(media, null);
    }

    private async Task AuditRejectionAsync(Guid userId, Guid sessionId, DateTimeOffset now, CancellationToken cancellationToken)
    {
        await using var uow = await unitOfWorkFactory.BeginAsync(cancellationToken).ConfigureAwait(false);
        await uow.AuditEvents.AppendAsync(
            AuditEvent.Create(Guid.NewGuid(), userId, FlightEventTypes.MediaRejected, "flight_session", sessionId.ToString(), now),
            cancellationToken).ConfigureAwait(false);
        await uow.CommitAsync(cancellationToken).ConfigureAwait(false);
    }
}

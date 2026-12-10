using Microsoft.Extensions.Options;
using TrigunAeroOS.Application.Abstractions.Files;
using TrigunAeroOS.Application.Abstractions.Persistence;
using TrigunAeroOS.Application.FlightLogs;
using TrigunAeroOS.Application.Security;
using TrigunAeroOS.Application.Settings;
using TrigunAeroOS.Application.Telemetry;
using TrigunAeroOS.Application.Video;
using TrigunAeroOS.Domain.Connections;
using TrigunAeroOS.Domain.FlightSessions;
using TrigunAeroOS.Domain.Security;

namespace TrigunAeroOS.Application.Diagnostics;

/// <summary>Something an operator should look at.</summary>
public sealed record DiagnosticWarning(string Code, string Message);

/// <summary>One view of connection, parser, queue, recording, video and storage health (blueprint 12).</summary>
public sealed record DiagnosticsSnapshot(
    DateTimeOffset TakenAtUtc,
    ConnectionState TelemetryState,
    TelemetryHealth TelemetryHealth,
    TelemetryCounters TelemetryCounters,
    RecorderStatus Recorder,
    VideoHealth Video,
    StorageHealth Storage,
    IReadOnlyDictionary<FlightSessionStatus, int> SessionsNeedingAttention,
    IReadOnlyList<DiagnosticWarning> Warnings);

/// <summary>
/// Gathers health from every subsystem into one snapshot, with plain-language warnings for the
/// things that need action: a full disk, a failed recording, dropped samples, corrupt sessions.
/// </summary>
public sealed class DiagnosticsService(
    TelemetryConnectionManager telemetry,
    FlightRecorder recorder,
    VideoStreamMonitor video,
    IStorageHealthProbe storage,
    IUnitOfWorkFactory unitOfWorkFactory,
    AuthorizationService authorization,
    IOptions<AppSettings> settings,
    TimeProvider timeProvider)
{
    private const int AttentionCountLimit = 500;

    public async Task<DiagnosticsSnapshot> GetSnapshotAsync(CancellationToken cancellationToken)
    {
        await authorization.RequireAsync(Permission.ViewDiagnostics, cancellationToken).ConfigureAwait(false);

        var attention = new Dictionary<FlightSessionStatus, int>();
        await using (var uow = await unitOfWorkFactory.BeginAsync(cancellationToken).ConfigureAwait(false))
        {
            foreach (var status in new[] { FlightSessionStatus.Interrupted, FlightSessionStatus.Corrupt })
            {
                var list = await uow.FlightSessions.ListByStatusAsync(status, new PageRequest(0, AttentionCountLimit), cancellationToken).ConfigureAwait(false);
                attention[status] = list.Count;
            }
        }

        var counters = telemetry.Diagnostics.Read();
        var recorderStatus = recorder.Status;
        var videoHealth = video.Health;
        var disk = storage.Read();
        var warnings = new List<DiagnosticWarning>();

        var lowDiskBytes = (long)(settings.Value.Diagnostics ?? new DiagnosticsSettings()).LowDiskWarningMegabytes * 1024 * 1024;
        if (disk.FreeBytesOnDataDrive is { } free && free < lowDiskBytes)
        {
            warnings.Add(new("storage.low_disk", $"Only {free / (1024 * 1024)} MB free on the data drive. Recording stops if the disk fills."));
        }

        if (recorderStatus.State == RecorderState.Failed)
        {
            warnings.Add(new("recording.failed", recorderStatus.LastError ?? "The last recording stopped because of a write error."));
        }

        if (recorderStatus.RecordsDropped > 0)
        {
            warnings.Add(new("recording.dropped", $"{recorderStatus.RecordsDropped} samples could not be recorded; the session is marked as having gaps."));
        }

        if (counters.SubscriberDrops > 0 || counters.BufferOverflows > 0)
        {
            warnings.Add(new("telemetry.queue_saturated", "Telemetry queues overflowed; some samples were dropped (counted)."));
        }

        if (videoHealth.State is VideoStreamState.Stalled or VideoStreamState.Faulted)
        {
            warnings.Add(new("video.unhealthy", $"Video stream is {videoHealth.State}."));
        }

        if (attention.GetValueOrDefault(FlightSessionStatus.Corrupt) > 0)
        {
            warnings.Add(new("sessions.corrupt", "Some flight sessions failed their integrity check after an interruption."));
        }

        return new DiagnosticsSnapshot(
            timeProvider.GetUtcNow(),
            telemetry.State,
            telemetry.Snapshot().Health,
            counters,
            recorderStatus,
            videoHealth,
            disk,
            attention,
            warnings);
    }
}

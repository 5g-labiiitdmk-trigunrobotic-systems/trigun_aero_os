using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using TrigunAeroOS.Application.Abstractions.Files;
using TrigunAeroOS.Application.Abstractions.Video;
using TrigunAeroOS.Application.Diagnostics;
using TrigunAeroOS.Application.Security;
using TrigunAeroOS.Application.Settings;
using TrigunAeroOS.Application.Video;
using TrigunAeroOS.Domain.Connections;
using TrigunAeroOS.Domain.FlightSessions;
using TrigunAeroOS.Domain.Users;
using TrigunAeroOS.Infrastructure.FileStorage;
using TrigunAeroOS.Infrastructure.Tests.FlightLogs;
using TrigunAeroOS.Infrastructure.Tests.Persistence;
using TrigunAeroOS.Infrastructure.Tests.Security;
using TrigunAeroOS.Infrastructure.Video;
using static TrigunAeroOS.Infrastructure.Tests.FlightLogs.FlightRig;

namespace TrigunAeroOS.Infrastructure.Tests.Video;

/// <summary>Blueprint 13.3 "Video" and "Diagnostics" scenarios.</summary>
public sealed class VideoAndDiagnosticsTests
{
    private static readonly VideoSourceProfile TestPattern = new(TestPatternVideoProvider.ProviderName);

    private static (VideoStreamMonitor Monitor, TestPatternVideoProvider Provider) NewMonitor(Desk desk, TestDatabase db, TestPatternOptions options, Action<AppSettings>? configure = null)
    {
        var settings = new AppSettings();
        settings.Video.StallAfterMilliseconds = 150;
        configure?.Invoke(settings);
        var provider = new TestPatternVideoProvider(TimeProvider.System) { Options = options };
        var monitor = new VideoStreamMonitor([provider], desk.Authorization, db.UnitOfWork, Options.Create(settings), TimeProvider.System, NullLogger<VideoStreamMonitor>.Instance)
        {
            ReconnectPolicy = new ReconnectPolicy(2, TimeSpan.FromMilliseconds(10), TimeSpan.FromMilliseconds(20)),
        };
        return (monitor, provider);
    }

    [Fact]
    public async Task A_stream_runs_and_reports_frame_rate_and_age()
    {
        await using var h = await SecurityHarness.CreateAsync();
        await h.SignInAdminAsync();
        var (monitor, _) = NewMonitor(h.Desk, h.Db, new TestPatternOptions { FrameInterval = TimeSpan.FromMilliseconds(10) });
        await using (monitor)
        {
            await monitor.ConnectAsync(TestPattern, Ct);
            var frame = await monitor.Frames.ReadAsync();
            Assert.Equal(64, frame.Width);
            Assert.Equal("Gray8", frame.PixelFormat);
            Assert.Equal(64 * 48, frame.Data.Length);

            await Wait.UntilAsync(() => monitor.Health.FramesReceived >= 20);
            var health = monitor.Health;
            Assert.Equal(VideoStreamState.Streaming, health.State);
            Assert.Equal("TestPattern", health.Provider);
            Assert.True(health.FramesPerSecond > 0);
            Assert.True(health.LastFrameAge < TimeSpan.FromSeconds(1));

            await monitor.DisconnectAsync(Ct);
            Assert.Equal(VideoStreamState.Disconnected, monitor.Health.State);
        }
    }

    [Fact]
    public async Task Undecodable_frames_are_skipped_and_counted_and_a_full_queue_drops_the_oldest()
    {
        await using var h = await SecurityHarness.CreateAsync();
        await h.SignInAdminAsync();
        var (monitor, _) = NewMonitor(h.Desk, h.Db, new TestPatternOptions { FrameInterval = TimeSpan.FromMilliseconds(1), CorruptEvery = 5 }, s => s.Video.FrameQueueCapacity = 2);
        await using (monitor)
        {
            await monitor.ConnectAsync(TestPattern, Ct);
            await Wait.UntilAsync(() => monitor.Health.FramesReceived >= 40); // nobody reads the frames

            var health = monitor.Health;
            Assert.True(health.DecodeErrors >= 9, $"decode errors {health.DecodeErrors}");
            Assert.True(health.FramesDropped >= 30, $"dropped {health.FramesDropped}");
            Assert.Equal(VideoStreamState.Streaming, health.State);
        }
    }

    [Fact]
    public async Task A_silent_stream_is_reported_as_stalled_and_then_reconnected()
    {
        await using var h = await SecurityHarness.CreateAsync();
        await h.SignInAdminAsync();
        var (monitor, _) = NewMonitor(h.Desk, h.Db, new TestPatternOptions { FrameInterval = TimeSpan.FromMilliseconds(5), SilentAfterFrames = 3 });
        await using (monitor)
        {
            await monitor.ConnectAsync(TestPattern, Ct);
            await Wait.UntilAsync(() => monitor.Health.State == VideoStreamState.Stalled);
            await Wait.UntilAsync(() => monitor.Health.Reconnects >= 1);
            await Wait.UntilAsync(() => monitor.Health.FramesReceived >= 6, seconds: 10);

            var health = monitor.Health;
            Assert.True(health.Stalls >= 3);
            Assert.Equal("No video frames received for too long.", health.LastError);
        }
    }

    [Fact]
    public async Task A_source_that_never_opens_ends_faulted_after_the_retry_budget()
    {
        await using var h = await SecurityHarness.CreateAsync();
        await h.SignInAdminAsync();
        var (monitor, _) = NewMonitor(h.Desk, h.Db, new TestPatternOptions { FailOpens = 100 });
        await using (monitor)
        {
            await monitor.ConnectAsync(TestPattern, Ct);
            await Wait.UntilAsync(() => monitor.Health.State == VideoStreamState.Faulted);
            Assert.Equal(2, monitor.Health.Reconnects);
            Assert.Equal(0, monitor.Health.FramesReceived);
        }
    }

    [Fact]
    public async Task A_dropped_source_reconnects_and_streams_again()
    {
        await using var h = await SecurityHarness.CreateAsync();
        await h.SignInAdminAsync();
        var (monitor, _) = NewMonitor(h.Desk, h.Db, new TestPatternOptions { FrameInterval = TimeSpan.FromMilliseconds(5), DisconnectAfterFrames = 5 });
        await using (monitor)
        {
            await monitor.ConnectAsync(TestPattern, Ct);
            await Wait.UntilAsync(() => monitor.Health.Reconnects >= 3);
            Assert.NotEqual(VideoStreamState.Faulted, monitor.Health.State);
            Assert.True(monitor.Health.FramesReceived >= 15);
        }
    }

    [Fact]
    public async Task Only_allowed_providers_and_permitted_users_can_open_video()
    {
        await using var h = await SecurityHarness.CreateAsync();
        await h.SignInAdminAsync();
        var (viewerId, viewer) = await h.CreateReadyUserAsync("viewer", UserRole.Viewer, "viewer passphrase 1");
        _ = viewerId;

        var (blocked, _) = NewMonitor(h.Desk, h.Db, new TestPatternOptions(), s => s.Video.AllowedProviders = []);
        await using (blocked)
        {
            var ex = await Assert.ThrowsAsync<AuthorizationDeniedException>(() => blocked.ConnectAsync(TestPattern, Ct));
            Assert.Equal(DenialReason.RuleViolation, ex.Reason);
            await Assert.ThrowsAsync<AuthorizationDeniedException>(() => blocked.ConnectAsync(new VideoSourceProfile("Rtsp"), Ct));
        }

        var (forViewer, _) = NewMonitor(viewer, h.Db, new TestPatternOptions());
        await using (forViewer)
        {
            await Assert.ThrowsAsync<AuthorizationDeniedException>(() => forViewer.ConnectAsync(TestPattern, Ct));
        }
    }

    [Fact]
    public async Task Video_recording_is_refused_unless_switched_on_and_supported()
    {
        await using var h = await SecurityHarness.CreateAsync();
        await h.SignInAdminAsync();
        var (off, _) = NewMonitor(h.Desk, h.Db, new TestPatternOptions());
        await using (off)
        {
            await off.ConnectAsync(TestPattern, Ct);
            var decision = await off.RequestRecordingAsync(Ct);
            Assert.False(decision.Allowed);
            Assert.Contains("switched off", decision.Reason, StringComparison.Ordinal);
        }

        var (on, _) = NewMonitor(h.Desk, h.Db, new TestPatternOptions(), s => s.Video.RecordingEnabled = true);
        await using (on)
        {
            Assert.Contains("No video stream", (await on.RequestRecordingAsync(Ct)).Reason, StringComparison.Ordinal);
            await on.ConnectAsync(TestPattern, Ct);
            var decision = await on.RequestRecordingAsync(Ct);
            Assert.False(decision.Allowed);
            Assert.Contains("does not support recording", decision.Reason, StringComparison.Ordinal);
        }
    }

    [Fact]
    public async Task Diagnostics_brings_every_subsystem_together_with_plain_warnings()
    {
        await using var rig = await FlightRig.CreateAsync();
        var corrupt = await rig.SeedSessionAsync([Sample(TestDatabase.T0)], FlightSessionStatus.Recording, indexes: [5], checkpoint: 1);
        _ = corrupt;
        await new Application.FlightLogs.FlightSessionRecoveryService(rig.Harness.Db.UnitOfWork, rig.Harness.Clock).MarkInterruptedSessionsAsync(Ct);
        var (video, _) = NewMonitor(rig.Harness.Desk, rig.Harness.Db, new TestPatternOptions { FailOpens = 100 });
        await using (video)
        {
            await video.ConnectAsync(TestPattern, Ct);
            await Wait.UntilAsync(() => video.Health.State == VideoStreamState.Faulted);
            var lowDisk = new FixedStorage(new StorageHealth(4096, 100L * 1024 * 1024, 1L << 40));
            var service = new DiagnosticsService(rig.Telemetry, rig.Recorder, video, lowDisk, rig.Harness.Db.UnitOfWork, rig.Harness.Desk.Authorization, Options.Create(rig.Settings), rig.Harness.Clock);

            var snapshot = await service.GetSnapshotAsync(Ct);

            Assert.Equal(1, snapshot.SessionsNeedingAttention[FlightSessionStatus.Corrupt]);
            Assert.Equal(VideoStreamState.Faulted, snapshot.Video.State);
            Assert.Equal(["sessions.corrupt", "storage.low_disk", "video.unhealthy"], snapshot.Warnings.Select(w => w.Code).Order(StringComparer.Ordinal));
            Assert.Contains("100 MB free", snapshot.Warnings.Single(w => w.Code == "storage.low_disk").Message, StringComparison.Ordinal);

            var (_, viewer) = await rig.Harness.CreateReadyUserAsync("viewer", UserRole.Viewer, "viewer passphrase 1");
            var forViewer = new DiagnosticsService(rig.Telemetry, rig.Recorder, video, lowDisk, rig.Harness.Db.UnitOfWork, viewer.Authorization, Options.Create(rig.Settings), rig.Harness.Clock);
            await Assert.ThrowsAsync<AuthorizationDeniedException>(() => forViewer.GetSnapshotAsync(Ct));
        }
    }

    [Fact]
    public async Task The_storage_probe_reads_the_real_data_drive()
    {
        await using var db = await TestDatabase.CreateAsync();
        var health = new StorageHealthProbe(db.Paths).Read();
        Assert.True(health.FreeBytesOnDataDrive > 0);
        Assert.True(health.TotalBytesOnDataDrive >= health.FreeBytesOnDataDrive);
        Assert.True(health.DatabaseBytes > 0);
    }

    private sealed class FixedStorage(StorageHealth health) : IStorageHealthProbe
    {
        public StorageHealth Read() => health;
    }
}

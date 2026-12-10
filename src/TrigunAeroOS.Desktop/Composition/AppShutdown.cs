using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using TrigunAeroOS.Application.Abstractions.Persistence;
using TrigunAeroOS.Application.Security;

namespace TrigunAeroOS.Desktop.Composition;

/// <summary>
/// The work done when the application closes. Disposing the host stops a running recording
/// (marking it Completed), closes the telemetry and video sources, and releases the data-folder
/// lock. Everything here avoids the UI thread, so the caller may block on it at exit: an
/// <c>async void</c> exit handler would let the process end half-way (Phase 7 defect D-3).
/// </summary>
internal static partial class AppShutdown
{
    public static async Task RunAsync(IHost host, ILogger? logger)
    {
        ArgumentNullException.ThrowIfNull(host);
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(5));
        try
        {
            await host.Services.GetRequiredService<AuthenticationService>().EndSessionOnExitAsync(timeout.Token).ConfigureAwait(false);
        }
        catch (Exception ex) when (ex is PersistenceException or OperationCanceledException)
        {
            // Not fatal: the next start closes any session left open.
            if (logger is not null)
            {
                LogSessionCloseFailed(logger, ex);
            }
        }

        await host.StopAsync(timeout.Token).ConfigureAwait(false);
        if (host is IAsyncDisposable asyncHost)
        {
            await asyncHost.DisposeAsync().ConfigureAwait(false);
        }
        else
        {
            host.Dispose();
        }
    }

    [LoggerMessage(EventId = 1002, Level = LogLevel.Warning, Message = "Could not end the session on exit")]
    private static partial void LogSessionCloseFailed(ILogger logger, Exception exception);
}

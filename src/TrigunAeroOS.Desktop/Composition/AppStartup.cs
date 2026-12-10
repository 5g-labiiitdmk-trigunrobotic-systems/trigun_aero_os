using Microsoft.Extensions.DependencyInjection;
using TrigunAeroOS.Application.Abstractions.Persistence;
using TrigunAeroOS.Application.FlightLogs;
using TrigunAeroOS.Application.Security;

namespace TrigunAeroOS.Desktop.Composition;

/// <summary>
/// The work done once at start-up, before the window appears, in this order. Shared by the
/// application and its UI automation test so the test starts the app exactly as users do.
/// </summary>
internal static class AppStartup
{
    public static Task RunAsync(IServiceProvider services) =>

        // Database work runs off the UI thread (blueprint 12: no blocking I/O on the UI thread).
        Task.Run(async () =>
        {
            await services.GetRequiredService<IDatabaseMaintenance>().InitializeAsync(CancellationToken.None).ConfigureAwait(false);
            await services.GetRequiredService<FlightSessionRecoveryService>().MarkInterruptedSessionsAsync(CancellationToken.None).ConfigureAwait(false);

            // A sign-in never survives a restart: sessions left open by a crash are closed (APP-006).
            await services.GetRequiredService<AuthenticationService>().CloseOrphanedSessionsAsync(CancellationToken.None).ConfigureAwait(false);
        });
}

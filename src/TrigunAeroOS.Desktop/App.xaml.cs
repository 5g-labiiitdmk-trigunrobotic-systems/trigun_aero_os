using System.Windows;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using TrigunAeroOS.Application.Abstractions.Files;
using TrigunAeroOS.Application.Abstractions.Persistence;
using TrigunAeroOS.Application.FlightLogs;
using TrigunAeroOS.Application.Security;
using TrigunAeroOS.Desktop.Composition;
using TrigunAeroOS.Desktop.ViewModels;
using TrigunAeroOS.Desktop.Views;

namespace TrigunAeroOS.Desktop;

/// <summary>
/// Application entry point. Builds the host, validates configuration, prepares the database,
/// runs the recovery scan, then shows the shell.
/// </summary>
public partial class App
{
    private IHost? _host;

    protected override async void OnStartup(StartupEventArgs e)
    {
        base.OnStartup(e);

        try
        {
            _host = HostFactory.Create(AppContext.BaseDirectory, Environment.CurrentDirectory);
            await _host.StartAsync().ConfigureAwait(true);

            // Database work runs off the UI thread (blueprint 12: no blocking I/O on the UI thread).
            var services = _host.Services;
            await Task.Run(async () =>
            {
                await services.GetRequiredService<IDatabaseMaintenance>().InitializeAsync(CancellationToken.None).ConfigureAwait(false);
                await services.GetRequiredService<FlightSessionRecoveryService>().MarkInterruptedSessionsAsync(CancellationToken.None).ConfigureAwait(false);

                // A sign-in never survives a restart: sessions left open by a crash are closed (APP-006).
                await services.GetRequiredService<AuthenticationService>().CloseOrphanedSessionsAsync(CancellationToken.None).ConfigureAwait(false);
            }).ConfigureAwait(true);
        }
        catch (ApplicationAlreadyRunningException ex)
        {
            FailStartup(ex.Message);
            return;
        }
        catch (OptionsValidationException ex)
        {
            // Validation messages name settings, never their values, so they are safe to show.
            FailStartup("Trigun AeroOS could not start because its configuration is invalid:\n\n" + string.Join("\n", ex.Failures));
            return;
        }
        catch (FormatException ex)
        {
            FailStartup("Trigun AeroOS could not read its configuration:\n\n" + ex.Message);
            return;
        }
        catch (PersistenceException ex)
        {
            if (_host?.Services.GetService<ILogger<App>>() is { } logger)
            {
                LogDatabaseStartupFailed(logger, ex, ex.Kind);
            }

            FailStartup("Trigun AeroOS could not open its database:\n\n" + ex.Message);
            return;
        }

        var shell = _host.Services.GetRequiredService<ShellWindow>();
        MainWindow = shell;
        shell.Show();

        try
        {
            await _host.Services.GetRequiredService<ShellViewModel>().InitializeAsync().ConfigureAwait(true);
        }
        catch (PersistenceException ex)
        {
            if (_host.Services.GetService<ILogger<App>>() is { } logger)
            {
                LogDatabaseStartupFailed(logger, ex, ex.Kind);
            }

            FailStartup("Trigun AeroOS could not read its user accounts:\n\n" + ex.Message);
        }
    }

    protected override async void OnExit(ExitEventArgs e)
    {
        if (_host is not null)
        {
            using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(5));
            try
            {
                await _host.Services.GetRequiredService<AuthenticationService>().EndSessionOnExitAsync(timeout.Token).ConfigureAwait(true);
            }
            catch (Exception ex) when (ex is PersistenceException or OperationCanceledException)
            {
                // Not fatal: the next start closes any session left open.
                if (_host.Services.GetService<ILogger<App>>() is { } logger)
                {
                    LogSessionCloseFailed(logger, ex);
                }
            }

            await _host.StopAsync(timeout.Token).ConfigureAwait(true);
            _host.Dispose();
        }

        base.OnExit(e);
    }

    [LoggerMessage(EventId = 1001, Level = LogLevel.Critical, Message = "Database startup failed ({Kind})")]
    private static partial void LogDatabaseStartupFailed(ILogger logger, Exception exception, PersistenceErrorKind kind);

    [LoggerMessage(EventId = 1002, Level = LogLevel.Warning, Message = "Could not end the session on exit")]
    private static partial void LogSessionCloseFailed(ILogger logger, Exception exception);

    private void FailStartup(string message)
    {
        MessageBox.Show(message, "Trigun AeroOS", MessageBoxButton.OK, MessageBoxImage.Error);
        Shutdown(1);
    }
}

using System.Windows;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using TrigunAeroOS.Application.Abstractions.Files;
using TrigunAeroOS.Application.Abstractions.Persistence;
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
            await AppStartup.RunAsync(_host.Services).ConfigureAwait(true);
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

    /// <summary>Waits for the shutdown work (bounded), so a recording is closed properly before the process ends.</summary>
    protected override void OnExit(ExitEventArgs e)
    {
        if (_host is { } host)
        {
            var logger = host.Services.GetService<ILogger<App>>();
            if (!Task.Run(() => AppShutdown.RunAsync(host, logger)).Wait(TimeSpan.FromSeconds(20)) && logger is not null)
            {
                LogShutdownTimedOut(logger);
            }
        }

        base.OnExit(e);
    }

    [LoggerMessage(EventId = 1001, Level = LogLevel.Critical, Message = "Database startup failed ({Kind})")]
    private static partial void LogDatabaseStartupFailed(ILogger logger, Exception exception, PersistenceErrorKind kind);

    [LoggerMessage(EventId = 1003, Level = LogLevel.Warning, Message = "Shutdown did not finish in time; the next start recovers anything left open")]
    private static partial void LogShutdownTimedOut(ILogger logger);

    private void FailStartup(string message)
    {
        MessageBox.Show(message, "Trigun AeroOS", MessageBoxButton.OK, MessageBoxImage.Error);
        Shutdown(1);
    }
}

using System.Windows;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Options;
using TrigunAeroOS.Desktop.Composition;
using TrigunAeroOS.Desktop.Views;

namespace TrigunAeroOS.Desktop;

/// <summary>Application entry point. Builds the host, validates configuration, then shows the shell.</summary>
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
        }
        catch (OptionsValidationException ex)
        {
            // Validation messages name settings, never their values, so they are safe to show.
            FailStartup("Trigun AeroOS could not start because its configuration is invalid:\n\n"
                        + string.Join("\n", ex.Failures));
            return;
        }
        catch (FormatException ex)
        {
            FailStartup("Trigun AeroOS could not read its configuration:\n\n" + ex.Message);
            return;
        }

        var shell = _host.Services.GetRequiredService<ShellWindow>();
        MainWindow = shell;
        shell.Show();
    }

    protected override async void OnExit(ExitEventArgs e)
    {
        if (_host is not null)
        {
            using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(5));
            await _host.StopAsync(timeout.Token).ConfigureAwait(true);
            _host.Dispose();
        }

        base.OnExit(e);
    }

    private void FailStartup(string message)
    {
        MessageBox.Show(message, "Trigun AeroOS", MessageBoxButton.OK, MessageBoxImage.Error);
        Shutdown(1);
    }
}

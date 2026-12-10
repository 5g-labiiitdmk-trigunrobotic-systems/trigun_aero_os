using System.Diagnostics;
using System.IO;
using System.Text;
using System.Windows;
using Microsoft.Data.Sqlite;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using TrigunAeroOS.Application.Abstractions.Files;
using TrigunAeroOS.Application.Abstractions.Persistence;
using TrigunAeroOS.Application.FlightLogs;
using TrigunAeroOS.Desktop.Composition;
using TrigunAeroOS.Desktop.Presentation;
using TrigunAeroOS.Desktop.ViewModels;
using TrigunAeroOS.Desktop.ViewModels.Pages;
using TrigunAeroOS.Desktop.Views;
using TrigunAeroOS.Domain.FlightSessions;

namespace TrigunAeroOS.Desktop.Tests;

/// <summary>
/// Phase 7 UI automation: the real application (real composition root, settings file, data
/// folder, database and window) is started the way users start it, then driven through every
/// menu entry with simulator telemetry and a recording, closed, and started again. Any binding
/// error WPF reports while doing so fails the test, which catches misspelt property names that
/// compile and load without complaint.
/// </summary>
public sealed class UiAutomationTests : IDisposable
{
    private readonly string _root = Directory.CreateTempSubdirectory("trigun-ui-").FullName;

    [Fact]
    public void The_application_opens_every_screen_records_simulator_data_and_closes_cleanly() => WpfThread.Run(async () =>
    {
        var bindingErrors = new BindingErrorListener();
        PresentationTraceSources.Refresh();
        PresentationTraceSources.DataBindingSource.Listeners.Add(bindingErrors);
        PresentationTraceSources.DataBindingSource.Switch.Level = SourceLevels.Error;
        try
        {
            var settingsDirectory = WriteSettings();
            Guid sessionId;

            var host = HostFactory.Create(settingsDirectory, _root);
            await host.StartAsync();
            await AppStartup.RunAsync(host.Services);

            // A second copy over the same data folder is refused while this one runs.
            Assert.Throws<ApplicationAlreadyRunningException>(() => HostFactory.Create(settingsDirectory, _root));

            var window = host.Services.GetRequiredService<ShellWindow>();
            var shell = host.Services.GetRequiredService<ShellViewModel>();
            window.ShowActivated = false;
            window.Show();
            await shell.InitializeAsync();
            await WpfThread.Settle();

            // No sign-in screen: the app opens on Mission Control as the local administrator.
            Assert.True(shell.IsSignedIn);
            Assert.IsType<MissionControlViewModel>(shell.CurrentPage);
            Assert.Contains("Administrator", shell.UserText, StringComparison.Ordinal);

            // Every menu entry opens its page without an error message.
            foreach (var item in shell.Navigation)
            {
                await OpenAsync(shell, item.Section);
                Assert.True(shell.CurrentPage?.Message is null, $"{item.Title}: {shell.CurrentPage?.Message}");
            }

            // Fleet: add a vehicle.
            var fleet = await OpenAsync<FleetViewModel>(shell, Section.Fleet);
            fleet.Name = "Quad 1";
            await fleet.CreateCommand.ExecuteAsync(null);
            Assert.Single(fleet.Vehicles);

            // Flight Operations: connect the simulator and record.
            var operations = await OpenAsync<FlightOperationsViewModel>(shell, Section.FlightOperations);
            await operations.ConnectCommand.ExecuteAsync(null);
            Assert.Equal("Connection: Connected", operations.Message);
            await operations.StartRecordingCommand.ExecuteAsync(null);
            Assert.Equal("Recording started.", operations.Message);

            // Mission Control shows live values once the shell has ticked.
            await OpenAsync(shell, Section.MissionControl);
            for (var i = 0; i < 6; i++)
            {
                await Task.Delay(250);
                await shell.TickAsync();
            }

            await WpfThread.Settle();
            Assert.Equal(Tone.Good, shell.Live.Link.Tone);
            Assert.NotEqual(Display.Missing, shell.Live.AltitudeText);
            Assert.NotEqual(Display.Missing, shell.Live.LatitudeText);
            Assert.NotEmpty(shell.Live.AltitudeHistory);
            Assert.Equal("Active", shell.Live.Recording.Value);

            operations = await OpenAsync<FlightOperationsViewModel>(shell, Section.FlightOperations);
            await operations.StopRecordingCommand.ExecuteAsync(null);
            Assert.StartsWith("Recording stopped", operations.Message, StringComparison.Ordinal);
            await operations.DisconnectCommand.ExecuteAsync(null);

            // Data & Media and Analytics show the flight just recorded, selected on opening.
            var data = await OpenAsync<DataMediaViewModel>(shell, Section.DataAndMedia);
            Assert.Single(data.Sessions);
            sessionId = data.Sessions[0].Session.Id;
            await data.ExportCsvCommand.ExecuteAsync(null);
            await data.VerifyCommand.ExecuteAsync(null);
            Assert.Contains("checksum matches", data.Message, StringComparison.Ordinal);

            var analytics = await OpenAsync<AnalyticsViewModel>(shell, Section.Analytics);
            Assert.NotNull(analytics.SelectedSession);
            Assert.NotEmpty(analytics.Facts);
            Assert.NotEmpty(analytics.Altitudes);

            // Close as a user does, then shut down the way the application does at exit.
            window.Close();
            await AppShutdown.RunAsync(host, logger: null);

            // Start again: nothing was left open, and the recording is Completed, not recovered.
            var again = HostFactory.Create(settingsDirectory, _root);
            await again.StartAsync();
            await AppStartup.RunAsync(again.Services);
            await using (var uow = await again.Services.GetRequiredService<IUnitOfWorkFactory>().BeginAsync(CancellationToken.None))
            {
                var session = await uow.FlightSessions.GetByIdAsync(sessionId, CancellationToken.None);
                Assert.Equal(FlightSessionStatus.Completed, session!.Status);
                Assert.Empty(await uow.Sessions.ListOpenAsync(null, CancellationToken.None));
            }

            await AppShutdown.RunAsync(again, logger: null);
            Assert.True(bindingErrors.Errors.Count == 0, "Binding errors:\n" + string.Join("\n", bindingErrors.Errors));
        }
        finally
        {
            PresentationTraceSources.DataBindingSource.Listeners.Remove(bindingErrors);
            bindingErrors.Dispose();
        }
    });

    public void Dispose()
    {
        SqliteConnection.ClearAllPools();
        try
        {
            Directory.Delete(_root, recursive: true);
        }
        catch (IOException)
        {
            // Log files may still be closing; the temp folder is cleaned up by the OS.
        }
    }

    private static async Task<T> OpenAsync<T>(ShellViewModel shell, Section section)
        where T : PageViewModel
    {
        await OpenAsync(shell, section);
        return Assert.IsType<T>(shell.CurrentPage);
    }

    private static async Task OpenAsync(ShellViewModel shell, Section section)
    {
        await shell.NavigateAsync(section);

        // Selection-driven loading runs after the page's own load; let it and the layout finish.
        for (var i = 0; i < 20 && shell.CurrentPage?.IsBusy == true; i++)
        {
            await Task.Delay(50);
        }

        await WpfThread.Settle();
    }

    private string WriteSettings()
    {
        var settings = Path.Combine(_root, "settings");
        Directory.CreateDirectory(settings);
        var data = Path.Combine(_root, "data").Replace("\\", "\\\\", StringComparison.Ordinal);
        File.WriteAllText(Path.Combine(settings, "appsettings.json"), $$"""
            {
              "TrigunAeroOS": {
                "DataDirectory": "{{data}}",
                "DatabasePath": "Data/trigun-aeroos.db",
                "Security": { "SignInMode": "Automatic" },
                "Recording": { "FlushIntervalMilliseconds": 100 }
              }
            }
            """, new UTF8Encoding(false));
        return settings;
    }

    private sealed class BindingErrorListener : TraceListener
    {
        private readonly StringBuilder _line = new();

        public List<string> Errors { get; } = [];

        public override void Write(string? message) => _line.Append(message);

        public override void WriteLine(string? message)
        {
            _line.Append(message);
            Errors.Add(_line.ToString());
            _line.Clear();
        }
    }
}

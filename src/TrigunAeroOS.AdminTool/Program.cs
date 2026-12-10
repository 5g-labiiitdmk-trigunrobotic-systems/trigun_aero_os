using System.Text;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Options;
using Serilog;
using TrigunAeroOS.Application;
using TrigunAeroOS.Application.Abstractions.Files;
using TrigunAeroOS.Application.Abstractions.Persistence;
using TrigunAeroOS.Application.Security;
using TrigunAeroOS.Application.Settings;
using TrigunAeroOS.Infrastructure;
using TrigunAeroOS.Infrastructure.Configuration;
using TrigunAeroOS.Infrastructure.FileStorage;
using TrigunAeroOS.Infrastructure.Logging;

namespace TrigunAeroOS.AdminTool;

/// <summary>
/// Usage: <c>TrigunAeroOS.AdminTool reset-admin-password &lt;username&gt;</c>, from an elevated prompt.
/// The temporary password is typed at a hidden prompt, never passed on the command line, so it
/// does not end up in shell history or process listings.
/// </summary>
internal static class Program
{
    private const string Usage = "Usage: TrigunAeroOS.AdminTool reset-admin-password <username>\nRun from a Command Prompt opened with \"Run as administrator\". Close Trigun AeroOS first.";

    public static async Task<int> Main(string[] args)
    {
        if (args.Length != 2 || !string.Equals(args[0], "reset-admin-password", StringComparison.OrdinalIgnoreCase))
        {
            await Console.Error.WriteLineAsync(Usage).ConfigureAwait(false);
            return 2;
        }

        try
        {
            await using var services = BuildServices();
            await services.GetRequiredService<IDatabaseMaintenance>().InitializeAsync(CancellationToken.None).ConfigureAwait(false);

            var first = ReadHidden("Temporary password (at least 12 characters): ");
            var second = ReadHidden("Type it again: ");
            if (!string.Equals(first, second, StringComparison.Ordinal))
            {
                await Console.Error.WriteLineAsync("The two passwords do not match. Nothing was changed.").ConfigureAwait(false);
                return 1;
            }

            var result = await services.GetRequiredService<AdministratorRecoveryService>()
                .ResetAdministratorPasswordAsync(args[1], first, CancellationToken.None).ConfigureAwait(false);
            if (!result.Succeeded)
            {
                await Console.Error.WriteLineAsync(result.Error + " Nothing was changed.").ConfigureAwait(false);
                return 1;
            }

            Console.WriteLine("Done. Sign in with the temporary password; you will be asked to choose a new one.");
            return 0;
        }
        catch (ApplicationAlreadyRunningException)
        {
            await Console.Error.WriteLineAsync("Trigun AeroOS is open on this computer, possibly by another Windows user. Close it first. Nothing was changed.").ConfigureAwait(false);
            return 4;
        }
        catch (AuthorizationDeniedException ex)
        {
            await Console.Error.WriteLineAsync(ex.Message).ConfigureAwait(false);
            return 3;
        }
        catch (Exception ex) when (ex is PersistenceException or OptionsValidationException or FormatException)
        {
            await Console.Error.WriteLineAsync("Could not complete the reset: " + ex.Message).ConfigureAwait(false);
            return 1;
        }
    }

    private static ServiceProvider BuildServices()
    {
        var workingDirectory = Environment.CurrentDirectory;
        var configuration = AppConfigurationBuilder.Build(AppContext.BaseDirectory, workingDirectory, out var environment);
        var settings = configuration.GetSection(AppSettings.SectionName).Get<AppSettings>() ?? new AppSettings();
        var validation = new AppSettingsValidator().Validate(Options.DefaultName, settings);
        if (validation.Failed)
        {
            throw new OptionsValidationException(Options.DefaultName, typeof(AppSettings), validation.Failures);
        }

        var paths = AppDataPaths.FromSettings(settings, environment, workingDirectory);
        paths.EnsureCreated();

        // "Close Trigun AeroOS first" is enforced, not just advised.
        var instanceLock = DataFolderLock.Acquire(paths);
        var services = new ServiceCollection();
        services.AddSingleton(_ => instanceLock);
        services.AddSerilog(TrigunLogging.CreateLogger(paths, configuration, settings.LogRetentionDays, environment.ToString()), dispose: true);
        services.AddTrigunApplication()
            .AddTrigunInfrastructure(configuration, environment, typeof(Program).Assembly, workingDirectory);
        var provider = services.BuildServiceProvider(new ServiceProviderOptions { ValidateOnBuild = true, ValidateScopes = true });

        // Resolved once so disposing the provider releases the lock.
        _ = provider.GetRequiredService<DataFolderLock>();
        return provider;
    }

    private static string ReadHidden(string prompt)
    {
        Console.Write(prompt);
        if (Console.IsInputRedirected)
        {
            return Console.ReadLine() ?? string.Empty;
        }

        var text = new StringBuilder();
        while (true)
        {
            var key = Console.ReadKey(intercept: true);
            if (key.Key == ConsoleKey.Enter)
            {
                Console.WriteLine();
                return text.ToString();
            }

            if (key.Key == ConsoleKey.Backspace)
            {
                if (text.Length > 0)
                {
                    text.Length--;
                }
            }
            else if (!char.IsControl(key.KeyChar))
            {
                text.Append(key.KeyChar);
            }
        }
    }
}

using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Options;
using Serilog;
using TrigunAeroOS.Application;
using TrigunAeroOS.Application.Settings;
using TrigunAeroOS.Desktop.ViewModels;
using TrigunAeroOS.Desktop.Views;
using TrigunAeroOS.Infrastructure;
using TrigunAeroOS.Infrastructure.Configuration;
using TrigunAeroOS.Infrastructure.FileStorage;
using TrigunAeroOS.Infrastructure.Logging;

namespace TrigunAeroOS.Desktop.Composition;

/// <summary>
/// Composition root. This is the only place in the Desktop project that may use Infrastructure types (ADR-0002).
/// </summary>
internal static class HostFactory
{
    public static IHost Create(string settingsDirectory, string workingDirectory)
    {
        var configuration = AppConfigurationBuilder.Build(settingsDirectory, workingDirectory, out var environment);

        // Settings are validated before anything touches the disk, so a bad path never creates folders.
        var settings = configuration.GetSection(AppSettings.SectionName).Get<AppSettings>() ?? new AppSettings();
        var validation = new AppSettingsValidator().Validate(Options.DefaultName, settings);
        if (validation.Failed)
        {
            throw new OptionsValidationException(Options.DefaultName, typeof(AppSettings), validation.Failures);
        }

        var paths = AppDataPaths.FromSettings(settings, environment, workingDirectory);
        paths.EnsureCreated();
        var logger = TrigunLogging.CreateLogger(paths, configuration, settings.LogRetentionDays, environment.ToString());

        var builder = Host.CreateApplicationBuilder(new HostApplicationBuilderSettings
        {
            DisableDefaults = true,
            EnvironmentName = environment.ToString(),
            ContentRootPath = settingsDirectory,
        });

        builder.Configuration.AddConfiguration(configuration);
        builder.Services.AddSerilog(logger, dispose: true);

        builder.Services
            .AddTrigunApplication()
            .AddTrigunInfrastructure(configuration, environment, typeof(HostFactory).Assembly, workingDirectory);

        builder.Services.AddSingleton<DesktopServices>();
        builder.Services.AddSingleton<ShellViewModel>();
        builder.Services.AddSingleton<ShellWindow>();

        return builder.Build();
    }
}

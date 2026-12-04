using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using TrigunAeroOS.Application;
using TrigunAeroOS.Desktop.ViewModels;
using TrigunAeroOS.Desktop.Views;
using TrigunAeroOS.Infrastructure;
using TrigunAeroOS.Infrastructure.Configuration;

namespace TrigunAeroOS.Desktop.Composition;

/// <summary>
/// Composition root. This is the only place in the Desktop project that may use Infrastructure types (ADR-0002).
/// </summary>
internal static class HostFactory
{
    public static IHost Create(string settingsDirectory, string workingDirectory)
    {
        var configuration = AppConfigurationBuilder.Build(settingsDirectory, workingDirectory, out var environment);

        var builder = Host.CreateApplicationBuilder(new HostApplicationBuilderSettings
        {
            DisableDefaults = true,
            EnvironmentName = environment.ToString(),
            ContentRootPath = settingsDirectory,
        });

        builder.Configuration.AddConfiguration(configuration);

        // Phase 1 logs to the debugger only. Structured file logging (Serilog) arrives with Phase 2 (ADR-0003).
        builder.Logging.AddConfiguration(configuration.GetSection("Logging"));
        builder.Logging.AddDebug();

        builder.Services
            .AddTrigunApplication()
            .AddTrigunInfrastructure(configuration, environment, typeof(HostFactory).Assembly);

        builder.Services.AddSingleton<ShellViewModel>();
        builder.Services.AddSingleton<ShellWindow>();

        return builder.Build();
    }
}

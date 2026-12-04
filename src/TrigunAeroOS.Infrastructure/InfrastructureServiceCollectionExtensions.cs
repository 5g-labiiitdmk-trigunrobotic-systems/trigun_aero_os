using System.Reflection;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using TrigunAeroOS.Application.Diagnostics;
using TrigunAeroOS.Application.Settings;
using TrigunAeroOS.Infrastructure.Diagnostics;

namespace TrigunAeroOS.Infrastructure;

/// <summary>Registers infrastructure services and binds configuration.</summary>
public static class InfrastructureServiceCollectionExtensions
{
    public static IServiceCollection AddTrigunInfrastructure(
        this IServiceCollection services,
        IConfiguration configuration,
        AppEnvironment environment,
        Assembly entryAssembly)
    {
        ArgumentNullException.ThrowIfNull(services);
        ArgumentNullException.ThrowIfNull(configuration);
        ArgumentNullException.ThrowIfNull(entryAssembly);

        services.Configure<AppSettings>(configuration.GetSection(AppSettings.SectionName));
        services.AddSingleton<IApplicationInfoProvider>(new AssemblyApplicationInfoProvider(entryAssembly, environment));

        return services;
    }
}

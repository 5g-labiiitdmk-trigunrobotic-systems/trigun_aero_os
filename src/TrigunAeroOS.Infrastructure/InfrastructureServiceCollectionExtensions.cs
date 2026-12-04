using System.Reflection;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Options;
using TrigunAeroOS.Application.Abstractions.Persistence;
using TrigunAeroOS.Application.Diagnostics;
using TrigunAeroOS.Application.Settings;
using TrigunAeroOS.Infrastructure.Diagnostics;
using TrigunAeroOS.Infrastructure.FileStorage;
using TrigunAeroOS.Infrastructure.Persistence.Sqlite;

namespace TrigunAeroOS.Infrastructure;

/// <summary>Registers infrastructure services and binds configuration.</summary>
public static class InfrastructureServiceCollectionExtensions
{
    public static IServiceCollection AddTrigunInfrastructure(
        this IServiceCollection services,
        IConfiguration configuration,
        AppEnvironment environment,
        Assembly entryAssembly,
        string workingDirectory)
    {
        ArgumentNullException.ThrowIfNull(services);
        ArgumentNullException.ThrowIfNull(configuration);
        ArgumentNullException.ThrowIfNull(entryAssembly);
        ArgumentException.ThrowIfNullOrWhiteSpace(workingDirectory);

        services.Configure<AppSettings>(configuration.GetSection(AppSettings.SectionName));
        services.AddSingleton<IApplicationInfoProvider>(new AssemblyApplicationInfoProvider(entryAssembly, environment));

        services.AddSingleton(sp => AppDataPaths.FromSettings(sp.GetRequiredService<IOptions<AppSettings>>().Value, environment, workingDirectory));
        services.AddSingleton(sp => new SqliteConnectionFactory(sp.GetRequiredService<AppDataPaths>().DatabaseFile));
        services.AddSingleton<IUnitOfWorkFactory, SqliteUnitOfWorkFactory>();
        services.AddSingleton<IDatabaseMaintenance, SqliteDatabaseMaintenance>();

        return services;
    }
}

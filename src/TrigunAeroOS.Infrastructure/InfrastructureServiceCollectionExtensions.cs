using System.Reflection;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Options;
using TrigunAeroOS.Application.Abstractions.Files;
using TrigunAeroOS.Application.Abstractions.Gis;
using TrigunAeroOS.Application.Abstractions.Persistence;
using TrigunAeroOS.Application.Abstractions.Security;
using TrigunAeroOS.Application.Abstractions.Simulation;
using TrigunAeroOS.Application.Abstractions.Telemetry;
using TrigunAeroOS.Application.Abstractions.Video;
using TrigunAeroOS.Application.Diagnostics;
using TrigunAeroOS.Application.Settings;
using TrigunAeroOS.Infrastructure.Diagnostics;
using TrigunAeroOS.Infrastructure.FileStorage;
using TrigunAeroOS.Infrastructure.Gis;
using TrigunAeroOS.Infrastructure.Persistence.Sqlite;
using TrigunAeroOS.Infrastructure.Security;
using TrigunAeroOS.Infrastructure.Simulation;
using TrigunAeroOS.Infrastructure.Telemetry;
using TrigunAeroOS.Infrastructure.Video;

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
        services.AddSingleton<IPasswordHasher, Argon2idPasswordHasher>();
        services.AddSingleton<IOperatingSystemAdministrator, WindowsOperatingSystemAdministrator>();
        services.AddSingleton<SimulatedVehicle>();
        services.AddSingleton<ISimulatedVehicle>(sp => sp.GetRequiredService<SimulatedVehicle>());
        services.AddSingleton<TelemetryChannelFactory>();
        services.AddSingleton<ITelemetryChannelFactory>(sp => sp.GetRequiredService<TelemetryChannelFactory>());
        services.AddSingleton<ITelemetrySourceCatalog>(sp => sp.GetRequiredService<TelemetryChannelFactory>());
        services.AddSingleton<Application.Abstractions.Input.IGamepad, Input.XInputGamepad>();
        services.AddSingleton<Application.Abstractions.Maps.IMapTileProvider, Maps.CachingTileProvider>();
        services.AddSingleton<IGisFileInspector, GeoJsonFileInspector>();
        services.AddSingleton<IMapFileStore, MapFileStore>();
        services.AddSingleton<IGeometryService, NtsGeometryService>();
        services.AddSingleton<IManagedFileStore, ManagedFileStore>();
        services.AddSingleton<IStorageHealthProbe, StorageHealthProbe>();
        services.AddSingleton<IUserPreferenceStore, UserPreferenceStore>();
        services.AddSingleton<IVideoProvider, TestPatternVideoProvider>();

        return services;
    }
}

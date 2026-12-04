using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Options;
using TrigunAeroOS.Application.Settings;

namespace TrigunAeroOS.Application;

/// <summary>Registers application-layer services.</summary>
public static class ApplicationServiceCollectionExtensions
{
    public static IServiceCollection AddTrigunApplication(this IServiceCollection services)
    {
        ArgumentNullException.ThrowIfNull(services);

        services.AddOptions<AppSettings>().ValidateOnStart();
        services.AddSingleton<IValidateOptions<AppSettings>, AppSettingsValidator>();

        return services;
    }
}

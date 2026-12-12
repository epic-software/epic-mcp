using Epic.Infra.Hosted.Addressing;
using Epic.Infra.Hosted.SignIn;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;

namespace Epic.Infra.Hosted.Http;

/// <summary>
/// Registers the connection to the configured host.
/// </summary>
public static class HostConnectionServiceCollectionExtensions
{
    /// <summary>
    /// Adds the connection to a host. A transport or a token source that is already registered stays.
    /// </summary>
    /// <param name="services">The services of the local host.</param>
    /// <param name="settings">The validated settings.</param>
    /// <returns>The same services.</returns>
    public static IServiceCollection AddHostConnection(this IServiceCollection services, HostSettings settings)
    {
        ArgumentNullException.ThrowIfNull(services);
        ArgumentNullException.ThrowIfNull(settings);
        services.TryAddSingleton(settings);
        services.TryAddSingleton<IHostAccessTokens, SignedOut>();
        services.TryAddSingleton(static _ => HostTransport.Create());
        services.TryAddSingleton(provider => new HostConnection(provider.GetRequiredService<HostSettings>().Address,
            provider.GetRequiredService<HostTransport>(), provider.GetRequiredService<IHostAccessTokens>()));
        return services;
    }
}

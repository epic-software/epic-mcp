using Epic.Infra.Hosted.Addressing;
using Epic.Infra.Hosted.SignIn;
using Epic.Infra.Hosted.SignIn.Cache;
using Epic.Infra.Hosted.SignIn.Discovery;
using Epic.Infra.Hosted.SignIn.Flow;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;

namespace Epic.Infra.Hosted.Http;

/// <summary>
/// Registers the connection to a host.
/// </summary>
public static class HostConnectionServiceCollectionExtensions
{
    /// <summary>
    /// Adds the connection to the configured host, the kept sign-in that supplies its access token, and the sign-in
    /// itself. A registration that is already present is kept, so a test can supply its own transport, token source
    /// or store.
    /// </summary>
    /// <param name="services">The services of the process.</param>
    /// <param name="settings">What connects local Epic to the host.</param>
    /// <returns>The same services.</returns>
    public static IServiceCollection AddHostConnection(this IServiceCollection services, HostSettings settings)
    {
        ArgumentNullException.ThrowIfNull(services);
        ArgumentNullException.ThrowIfNull(settings);
        services.TryAddSingleton(settings);
        services.TryAddSingleton(TimeProvider.System);
        services.TryAddSingleton(static _ => HostTransport.Create());
        services.TryAddSingleton<IHostTokenStore>(static provider =>
            new ProtectedHostTokenStore(provider.GetRequiredService<HostSettings>(), ProtectedHostTokenStore.DefaultDirectory,
                provider.GetRequiredService<TimeProvider>()));
        services.TryAddSingleton(static provider => new SignInHttp(provider.GetRequiredService<HostTransport>()));
        services.TryAddSingleton(static provider => new TokenEndpoint(provider.GetRequiredService<SignInHttp>()));
        services.TryAddSingleton<IHostAccessTokens>(static provider => new CachedHostAccessTokens(provider.GetRequiredService<HostSettings>(),
            provider.GetRequiredService<IHostTokenStore>(), provider.GetRequiredService<TokenEndpoint>(), provider.GetRequiredService<TimeProvider>()));
        services.TryAddSingleton(static provider => new HostConnection(provider.GetRequiredService<HostSettings>(),
            provider.GetRequiredService<HostTransport>(), provider.GetRequiredService<IHostAccessTokens>()));
        services.TryAddSingleton(static provider => new HostSignIn(provider.GetRequiredService<HostConnection>(),
            provider.GetRequiredService<HostSettings>(),
            new HostSignInDiscovery(provider.GetRequiredService<HostSettings>(), provider.GetRequiredService<SignInHttp>()),
            provider.GetRequiredService<TokenEndpoint>(), provider.GetRequiredService<IHostTokenStore>(), provider.GetRequiredService<TimeProvider>()));
        return services;
    }
}

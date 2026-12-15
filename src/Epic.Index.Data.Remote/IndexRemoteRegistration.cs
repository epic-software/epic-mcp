using Epic.Index.Data.Remote.Api;
using Epic.Index.Data.Remote.Operations;
using Epic.Infra.Hosted.Addressing;
using Epic.Infra.Hosted.Http;
using Epic.Infra.Hosted.SignIn;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;

namespace Epic.Index.Data.Remote;

/// <summary>
/// Registers the Index operations of the connected storage.
/// </summary>
public static class IndexRemoteRegistration
{
    /// <summary>
    /// Adds the Index operations of the connected storage under the key <see cref="IndexStorage.Connected"/>: the
    /// operations that a host carries out, and the <see cref="IIndexViewAccess"/> of the host under the same key. The host settings, transport and access token source are registered by the caller, as
    /// <see cref="HostConnectionServiceCollectionExtensions.AddHostConnection"/> does.
    /// </summary>
    /// <param name="services">The services of the local host.</param>
    /// <remarks>
    /// Nothing registered here opens the local database, so an operation of the connected storage neither reads nor
    /// writes the local Index tables. The operations are registered under a key and not as the application interfaces
    /// themselves, so a composition can offer the local storage next to them.
    /// </remarks>
    public static void AddIndexDataRemote(this IServiceCollection services) => services.AddIndexDataRemote(IndexApi.PageBytes);

    /// <summary>
    /// Adds the operations of connected mode with another size of a page than local Epic asks for by itself.
    /// </summary>
    /// <param name="services">The services of the local host.</param>
    /// <param name="pageBytes">The largest page of a list to ask the host for, in bytes.</param>
    internal static void AddIndexDataRemote(this IServiceCollection services, int pageBytes)
    {
        ArgumentNullException.ThrowIfNull(services);
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(pageBytes);
        services.TryAddSingleton(TimeProvider.System);
        // The API makes the connection of each call itself, over a token source that keeps what that call sent.
        services.AddSingleton(provider => new IndexApi(provider.GetRequiredService<HostSettings>(), provider.GetRequiredService<HostTransport>(),
            provider.GetRequiredService<IHostAccessTokens>(), pageBytes, provider.GetRequiredService<TimeProvider>()));
        services.AddKeyedSingleton(IndexStorage.Connected, static (provider, _) =>
        {
            IndexApi api = provider.GetRequiredService<IndexApi>();
            return new IndexOperations(new RemoteIndexCatalogs(api), new RemoteIndexDocuments(api), new RemoteIndexDossiers(api),
                new RemoteIndexOffer(api));
        });
        // A ticket lets the page of the app read from the host itself. It is no Index operation, so it stands beside them.
        services.AddKeyedSingleton<IIndexViewAccess>(IndexStorage.Connected,
            static (provider, _) => new RemoteIndexViewAccess(provider.GetRequiredService<IndexApi>()));
    }
}

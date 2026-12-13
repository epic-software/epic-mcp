using Epic.Index.Data.Remote.Api;
using Epic.Index.Data.Remote.Operations;
using Epic.Index.Data.Remote.Refusals;
using Epic.Infra.Hosted.Http;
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
    /// operations that a host carries out, and refusals for the operations that a host does not offer yet. The
    /// connection to the host is registered by the caller.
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
        services.AddSingleton(provider => new IndexApi(provider.GetRequiredService<HostConnection>(), pageBytes,
            provider.GetRequiredService<TimeProvider>()));
        services.AddKeyedSingleton(IndexStorage.Connected, static (provider, _) =>
        {
            IndexApi api = provider.GetRequiredService<IndexApi>();
            return new IndexOperations(new RemoteIndexCatalogs(api), new RemoteIndexDocuments(api),
                new IndexSummaries(new RefusingSummaryStore(), new RefusingDocumentStore()),
                new IndexDossiers(new RefusingDossierStore(), provider.GetRequiredService<TimeProvider>()));
        });
    }
}

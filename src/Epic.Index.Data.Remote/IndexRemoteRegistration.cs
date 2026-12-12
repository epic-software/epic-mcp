using Epic.Index.Data.Remote.Api;
using Epic.Index.Data.Remote.Operations;
using Epic.Index.Data.Remote.Refusals;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;

namespace Epic.Index.Data.Remote;

/// <summary>
/// Registers the Index operations of connected mode.
/// </summary>
public static class IndexRemoteRegistration
{
    /// <summary>
    /// Adds the operations that a host carries out, and refusing stores for the operations that connected mode does
    /// not offer yet. The connection to the host is registered by the caller.
    /// </summary>
    /// <param name="services">The services of the local host.</param>
    /// <remarks>
    /// Nothing registered here opens the local database, so a connected installation neither reads nor writes its
    /// local Index tables.
    /// </remarks>
    public static void AddIndexDataRemote(this IServiceCollection services)
    {
        ArgumentNullException.ThrowIfNull(services);
        services.TryAddSingleton(TimeProvider.System);
        services.AddSingleton<IndexApi>();
        services.AddSingleton<IIndexCatalogs, RemoteIndexCatalogs>();
        services.AddSingleton<IIndexDocuments, RemoteIndexDocuments>();
        services.AddSingleton<IIndexDocumentStore, RefusingDocumentStore>();
        services.AddSingleton<IIndexSummaryStore, RefusingSummaryStore>();
        services.AddSingleton<IDossierStore, RefusingDossierStore>();
    }
}

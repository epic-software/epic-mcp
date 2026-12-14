using Epic.Index;
using Microsoft.Extensions.DependencyInjection;

namespace Epic.Modules.Index;

/// <summary>
/// Supplies the storage of the indexes that an installation keeps itself.
/// </summary>
/// <remarks>
/// <para>
/// The module keeps these indexes in a SQLite database unless the host that composes it supplies another storage. A
/// host that keeps them somewhere else, such as a database server, implements this interface and hands it to
/// <see cref="IndexModule"/>.
/// </para>
/// <para>
/// An implementation registers every storage port of the module: <see cref="IIndexCatalogStore"/>,
/// <see cref="IIndexDocumentStore"/>, <see cref="IIndexDocumentReader"/>, <see cref="IIndexChangeStore"/>,
/// <see cref="IIndexSummaryStore"/>, <see cref="IDossierStore"/> and <see cref="IIndexPublishReceipts"/>. The module
/// resolves all of them, also for the tools a host does not offer, so a port whose operations a storage does not
/// have is registered with an implementation that refuses.
/// </para>
/// </remarks>
public interface IIndexStorageProvider
{
    /// <summary>
    /// Registers the storage ports of the Index module.
    /// </summary>
    /// <param name="services">The services of the host that composes the module.</param>
    void ConfigureServices(IServiceCollection services);

    /// <summary>
    /// Checks, before the module serves a request, that the storage is ready to be used.
    /// </summary>
    /// <param name="services">The services of the host.</param>
    /// <param name="cancellationToken">Ends the check.</param>
    /// <returns>Completion when the storage can serve requests. A failure stops the start of the host.</returns>
    ValueTask InitializeAsync(IServiceProvider services, CancellationToken cancellationToken);
}

using Epic.Index;
using Microsoft.Extensions.DependencyInjection;

namespace Epic.Modules.Index;

/// <summary>
/// Supplies the storage of the indexes that an installation keeps itself.
/// </summary>
/// <remarks>
/// <para>
/// The module opens no database itself. The process that composes it implements this interface for the database that
/// keeps the indexes, and hands it to <see cref="IndexModule"/>.
/// </para>
/// <para>
/// An implementation always registers the ports of the indexes themselves: <see cref="IIndexUnitOfWork"/>,
/// <see cref="IIndexCatalogReader"/> and <see cref="IDocumentPayloads"/>. The rules of the indexes are not its
/// concern: the module applies them on what the storage answers, so every storage decides alike. It states in
/// <see cref="Ports"/> which of the other ports it registers, and the module offers a tool only when its port is
/// served. <see cref="IIndexPublishReceipts"/> is optional: without it a publish works and keeps no receipt.
/// </para>
/// </remarks>
public interface IIndexStorageProvider
{
    /// <summary>
    /// Gets what the storage serves next to the indexes themselves.
    /// </summary>
    /// <value>The ports that <see cref="ConfigureServices"/> registers. It does not change after the storage is created.</value>
    IndexStoragePorts Ports { get; }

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

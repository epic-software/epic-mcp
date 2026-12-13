using Epic.Index;

namespace Epic.Modules.Index;

/// <summary>
/// Keeps document and dossier reads consistent across tools and resources.
/// </summary>
/// <remarks>
/// A tool reads the storage that its call names. A resource has an address and no storage, so it reads through
/// <see cref="ByAddressAsync"/>, which finds the storage that holds what the address names.
/// </remarks>
/// <param name="storages">The Index operations of each storage of the installation.</param>
internal sealed class IndexReads(IndexStorages storages)
{
    /// <summary>
    /// Reads what an address names from the storage that holds it.
    /// </summary>
    /// <remarks>
    /// <para>
    /// An address names a thing, not a place. An installation that is connected to a host reads the copy on this PC
    /// when this PC holds what the address names, and asks the host only otherwise. So the address in the receipt of
    /// a write on this PC is read here, and the identifiers of a local index are not sent to the host. An
    /// installation with one storage reads that one.
    /// </para>
    /// <para>
    /// Only "not found" passes the read on to the host. Any other failure of the local storage ends it: Epic then
    /// cannot tell whether the address names something on this PC, and does not send the address to the host to
    /// find out.
    /// </para>
    /// </remarks>
    /// <typeparam name="T">The type of the result.</typeparam>
    /// <param name="read">Reads what the address names from the storage it is given.</param>
    /// <returns>The result and the storage that answered.</returns>
    /// <exception cref="IndexNotFoundException">No storage of the installation holds what the address names.</exception>
    internal async Task<(T Value, IndexStorage Storage)> ByAddressAsync<T>(Func<IndexStorage, Task<T>> read)
    {
        IndexStorage own = storages.OfRead(null);
        if (own != IndexStorage.Local)
        {
            try
            {
                return (await read(IndexStorage.Local), IndexStorage.Local);
            }
            catch (IndexNotFoundException)
            {
                // This PC does not hold what the address names, so the storage of the installation answers.
            }
        }

        return (await read(own), own);
    }

    /// <summary>
    /// Frames the requested document window as third-party text.
    /// </summary>
    /// <param name="storage">The storage that keeps the index, or <see langword="null"/> for the installation's own.</param>
    /// <param name="workspaceId">The workspace that owns the index.</param>
    /// <param name="shortKey">The key of the index within the workspace.</param>
    /// <param name="documentId">The document to read.</param>
    /// <param name="offset">The character position to start reading at.</param>
    /// <param name="limit">The most characters to return.</param>
    /// <param name="cancellationToken">Cancels the read.</param>
    /// <returns>One window of the Markdown.</returns>
    internal async Task<DocumentTextResult> DocumentAsync(IndexStorage? storage, Guid workspaceId, string shortKey, string documentId,
        int offset, int limit, CancellationToken cancellationToken) =>
        DocumentTextResult.Read(
            await storages.For(storage).Documents.ReadMarkdownAsync(workspaceId, shortKey, documentId, cancellationToken), offset, limit);

    /// <summary>
    /// Frames the requested window of a dossier's main page.
    /// </summary>
    /// <param name="storage">The storage that keeps the index, or <see langword="null"/> for the installation's own.</param>
    /// <param name="workspaceId">The workspace that owns the index.</param>
    /// <param name="shortKey">The key of the index within the workspace.</param>
    /// <param name="dossierId">The dossier to read.</param>
    /// <param name="revisionId">The revision to read, or <see langword="null"/> for the current one.</param>
    /// <param name="offset">The character position of the main page to start reading at.</param>
    /// <param name="limit">The most characters of the main page to return.</param>
    /// <param name="cancellationToken">Cancels the read.</param>
    /// <returns>The entry view of the revision.</returns>
    internal async Task<DossierReadResult> DossierAsync(IndexStorage? storage, Guid workspaceId, string shortKey, Guid dossierId, Guid? revisionId,
        int offset, int limit, CancellationToken cancellationToken) =>
        DossierReadResult.From(
            await storages.For(storage).Dossiers.ReadDossierAsync(workspaceId, shortKey, dossierId, revisionId, cancellationToken), offset, limit);
}

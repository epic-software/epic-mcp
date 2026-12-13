using Epic.Index;

namespace Epic.ContractTests.Pairing;

/// <summary>
/// Keeps what one index of an <see cref="InMemoryPlace"/> holds.
/// </summary>
/// <param name="entry">The index as the place lists it.</param>
internal sealed class StoredIndex(IndexEntry entry)
{
    /// <summary>
    /// Gets the index as the place lists it.
    /// </summary>
    internal IndexEntry Entry { get; } = entry;

    /// <summary>
    /// Gets the folders of the index.
    /// </summary>
    internal List<IndexFolder> Folders { get; } = [];

    /// <summary>
    /// Gets the documents of the index with their bytes.
    /// </summary>
    internal List<StoredDocument> Documents { get; } = [];

    /// <summary>
    /// Gets the revisions of each dossier, oldest first.
    /// </summary>
    internal Dictionary<Guid, List<DossierDraft>> Dossiers { get; } = [];
}

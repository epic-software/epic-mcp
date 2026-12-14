namespace Epic.Modules.Index;

/// <summary>
/// Names what a storage serves next to the indexes themselves, with their documents and their dossiers.
/// </summary>
/// <remarks>
/// The module offers a tool only when the storage serves what the tool needs, and resolves nothing else. A storage
/// therefore registers no port for an operation it does not have.
/// </remarks>
[Flags]
public enum IndexStoragePorts
{
    /// <summary>
    /// The storage serves the indexes, their documents and their dossiers, and nothing else.
    /// </summary>
    None = 0,

    /// <summary>
    /// The storage registers <see cref="Epic.Index.IIndexSummaryStore"/>, so the module offers the summaries of documents.
    /// </summary>
    Summaries = 1,

    /// <summary>
    /// The storage registers <see cref="Epic.Index.IIndexChangeStore"/>, so the module offers typed requests.
    /// </summary>
    Changes = 2,

    /// <summary>
    /// The storage serves every operation of the module.
    /// </summary>
    All = Summaries | Changes
}

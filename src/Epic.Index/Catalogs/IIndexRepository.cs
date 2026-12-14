using Epic.Index.Domain;

namespace Epic.Index;

/// <summary>
/// Finds and keeps the indexes of the workspace of one unit of work.
/// </summary>
/// <remarks>
/// A key is compared exactly, character by character. A storage whose database compares text otherwise, such as one
/// that ignores a space at the end, answers as if it compared exactly.
/// </remarks>
public interface IIndexRepository
{
    /// <summary>
    /// Finds the index under a key.
    /// </summary>
    /// <param name="shortKey">The workspace-relative index key.</param>
    /// <param name="cancellationToken">Cancels the query.</param>
    /// <returns>The index as it is retained, or null when the workspace has none under that key.</returns>
    Task<IndexEntry?> FindAsync(string shortKey, CancellationToken cancellationToken);

    /// <summary>
    /// Stages a new index.
    /// </summary>
    /// <param name="index">The admitted index. Its key is free in this unit.</param>
    void Add(KnowledgeIndex index);
}

using Epic.Index.Domain;

namespace Epic.Index;

/// <summary>
/// Queries the workspace by the key that identifies an index.
/// </summary>
/// <remarks>
/// A key is compared exactly, character by character. A storage whose database compares text otherwise, such as one
/// that ignores a space at the end, answers as if it compared exactly.
/// </remarks>
public interface IIndexQueries
{
    /// <summary>
    /// Finds the index under a key.
    /// </summary>
    /// <param name="shortKey">The workspace-relative index key.</param>
    /// <param name="cancellationToken">Cancels the query.</param>
    /// <returns>The index as it is retained, or null when the workspace has none under that key.</returns>
    Task<IndexEntry?> FindAsync(string shortKey, CancellationToken cancellationToken);
}

/// <summary>
/// Stages new indexes in the workspace transaction.
/// </summary>
public interface IIndexRepository : IIndexQueries
{
    /// <summary>
    /// Stages a new index.
    /// </summary>
    /// <param name="index">The admitted index. Its key is free in this unit.</param>
    void Add(KnowledgeIndex index);
}

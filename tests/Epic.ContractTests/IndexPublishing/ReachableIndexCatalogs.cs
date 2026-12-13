using Epic.Index;

namespace Epic.ContractTests.IndexPublishing;

/// <summary>
/// Answers that this PC holds every index a test asks for, without a database. It creates nothing.
/// </summary>
/// <remarks>
/// A publish asks only whether the index may be reached. Listing its folders and documents for that costs a full read
/// of the index, so a list that one of the tools asks for fails the test.
/// </remarks>
internal sealed class ReachableIndexCatalogs : IIndexCatalogs
{
    /// <inheritdoc/>
    public Task<IndexCatalog> CatalogAsync(CancellationToken cancellationToken) => Task.FromResult(new IndexCatalog([], []));

    /// <inheritdoc/>
    public Task RequireIndexAsync(Guid workspaceId, string shortKey, CancellationToken cancellationToken) => Task.CompletedTask;

    /// <inheritdoc/>
    public Task<IndexSources> SourcesAsync(Guid workspaceId, string shortKey, CancellationToken cancellationToken) =>
        Task.FromException<IndexSources>(new NotSupportedException("A tool that carries an index asks whether it may be reached and lists nothing of it."));

    /// <inheritdoc/>
    public Task<IndexEntry> CreateIndexAsync(Guid workspaceId, string shortKey, string title, string description, CancellationToken cancellationToken) =>
        Task.FromException<IndexEntry>(new NotSupportedException("A tool that carries an index writes through the pairing only."));

    /// <inheritdoc/>
    public Task<IndexFolder> CreateFolderAsync(Guid workspaceId, string shortKey, string name, CancellationToken cancellationToken) =>
        Task.FromException<IndexFolder>(new NotSupportedException("A tool that carries an index writes through the pairing only."));
}

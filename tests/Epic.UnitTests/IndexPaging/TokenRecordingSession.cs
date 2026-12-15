using Epic.Index;

namespace Epic.UnitTests.IndexPaging;

/// <summary>
/// A session of a unit of work whose repositories note every call with the token it was given.
/// </summary>
/// <param name="inner">The session whose repositories answer the calls.</param>
/// <param name="calls">Where each call of a repository is noted.</param>
internal sealed class TokenRecordingSession(IIndexReadSession inner, List<(string Call, CancellationToken Token)> calls) : IIndexReadSession
{
    /// <inheritdoc/>
    public IIndexQueries Indexes { get; } = TokenRecordingProxy<IIndexQueries>.Wrap(inner.Indexes, calls);

    /// <inheritdoc/>
    public IIndexFolderQueries Folders { get; } = TokenRecordingProxy<IIndexFolderQueries>.Wrap(inner.Folders, calls);

    /// <inheritdoc/>
    public IIndexDocumentQueries Documents { get; } = TokenRecordingProxy<IIndexDocumentQueries>.Wrap(inner.Documents, calls);

    /// <inheritdoc/>
    public IDossierQueries Dossiers { get; } = TokenRecordingProxy<IDossierQueries>.Wrap(inner.Dossiers, calls);
}

using Epic.Index;

namespace Epic.UnitTests.IndexPaging;

/// <summary>
/// A session of a unit of work whose repositories note every call with the token it was given.
/// </summary>
/// <param name="inner">The session whose repositories answer the calls.</param>
/// <param name="calls">Where each call of a repository is noted.</param>
internal sealed class TokenRecordingSession(IIndexSession inner, List<(string Call, CancellationToken Token)> calls) : IIndexSession
{
    /// <inheritdoc/>
    public IIndexRepository Indexes { get; } = TokenRecordingProxy<IIndexRepository>.Wrap(inner.Indexes, calls);

    /// <inheritdoc/>
    public IIndexFolderRepository Folders { get; } = TokenRecordingProxy<IIndexFolderRepository>.Wrap(inner.Folders, calls);

    /// <inheritdoc/>
    public IIndexDocumentRepository Documents { get; } = TokenRecordingProxy<IIndexDocumentRepository>.Wrap(inner.Documents, calls);

    /// <inheritdoc/>
    public IDossierRepository Dossiers { get; } = TokenRecordingProxy<IDossierRepository>.Wrap(inner.Dossiers, calls);
}

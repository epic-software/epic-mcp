using Epic.Index.Domain;

namespace Epic.Index;

/// <summary>
/// Queries saved revisions within one workspace snapshot.
/// </summary>
/// <remarks>
/// A revision, a page revision and a statement revision never change after they are kept. The repository answers
/// what is retained and writes what a plan names. Whether a save is allowed is decided by the use case.
/// </remarks>
public interface IDossierQueries
{
    /// <summary>
    /// Lists the current revision of every dossier of an index, without page bodies.
    /// </summary>
    /// <param name="shortKey">The workspace-relative index key.</param>
    /// <param name="cancellationToken">Cancels the query.</param>
    /// <returns>One entry per dossier, in no stated order.</returns>
    Task<IReadOnlyList<DossierEntry>> ListHeadsAsync(string shortKey, CancellationToken cancellationToken);

    /// <summary>
    /// Projects only the dossier and revision IDs needed for comparison within this workspace and index.
    /// </summary>
    Task<IReadOnlySet<DossierVersion>> RetainedAsync(string shortKey, IReadOnlyCollection<DossierVersion> versions,
        CancellationToken cancellationToken);

    /// <summary>
    /// Lists the current revision of a bounded number of the dossiers of an index behind a dossier identity, in the order
    /// of the identities, without page bodies.
    /// </summary>
    /// <param name="shortKey">The workspace-relative index key.</param>
    /// <param name="after">The dossier identity the list starts behind, or null to start at the first dossier.</param>
    /// <param name="count">The most dossiers to list, at least 1.</param>
    /// <param name="cancellationToken">Cancels the query.</param>
    /// <returns>One entry for each dossier whose identity follows <paramref name="after"/>, at most <paramref name="count"/>.</returns>
    /// <exception cref="ArgumentOutOfRangeException"><paramref name="count"/> is less than 1.</exception>
    /// <remarks>
    /// It pages as <see cref="IIndexFolderQueries.ListAsync(string, Guid?, int, CancellationToken)"/> states. The
    /// whole list, <see cref="ListHeadsAsync(string, CancellationToken)"/>, stays for a reader that wants it. The read
    /// relies on every dossier having a revision, as a dossier is stored with its first revision in one unit and no
    /// revision is removed: a dossier without one would make the answer shorter than <paramref name="count"/> and so end
    /// the list early.
    /// </remarks>
    Task<IReadOnlyList<DossierEntry>> ListHeadsAsync(string shortKey, Guid? after, int count, CancellationToken cancellationToken);

    /// <summary>
    /// Finds a revision of a dossier in an index.
    /// </summary>
    /// <param name="shortKey">The workspace-relative index key.</param>
    /// <param name="dossierId">The dossier identity.</param>
    /// <param name="revisionId">The saved revision, or null for the current one.</param>
    /// <param name="cancellationToken">Cancels the query.</param>
    /// <returns>The revision, or null when the index holds no such dossier revision.</returns>
    Task<ISavedDossier?> FindAsync(string shortKey, Guid dossierId, Guid? revisionId, CancellationToken cancellationToken);

    /// <summary>
    /// Tells whether a dossier identity is in use in any index of the workspace.
    /// </summary>
    /// <param name="dossierId">The dossier identity.</param>
    /// <param name="cancellationToken">Cancels the query.</param>
    /// <returns>True when a dossier is retained under that identity.</returns>
    Task<bool> IsDossierUsedAsync(Guid dossierId, CancellationToken cancellationToken);

    /// <summary>
    /// Tells whether a revision identity is in use by any dossier of the workspace.
    /// </summary>
    /// <param name="revisionId">The revision identity.</param>
    /// <param name="cancellationToken">Cancels the query.</param>
    /// <returns>True when a revision is retained under that identity.</returns>
    Task<bool> IsRevisionUsedAsync(Guid revisionId, CancellationToken cancellationToken);

    /// <summary>
    /// Finds the dossier of the workspace that owns a page identity.
    /// </summary>
    /// <param name="pageId">The page identity, independent of its revisions.</param>
    /// <param name="cancellationToken">Cancels the query.</param>
    /// <returns>The identity of the owning dossier, or null when no dossier of the workspace has the page.</returns>
    Task<Guid?> FindPageOwnerAsync(Guid pageId, CancellationToken cancellationToken);

    /// <summary>
    /// Finds the retained revision of a page that holds exactly the content of an admitted page.
    /// </summary>
    /// <param name="head">The current revision of the dossier that owns the page.</param>
    /// <param name="page">The admitted page with its unexpanded Markdown and statement placements.</param>
    /// <param name="cancellationToken">Cancels the queries.</param>
    /// <returns>
    /// The page revision that <paramref name="head"/> pins when its title, Markdown and placements are those of
    /// <paramref name="page"/>; otherwise the newest retained revision of the page with that content; null when the
    /// dossier retains none.
    /// </returns>
    /// <remarks>Text is compared exactly, so two texts that differ only in spaces at their end are not the same.</remarks>
    Task<Guid?> FindUnchangedPageAsync(ISavedDossier head, DossierPage page, CancellationToken cancellationToken);

    /// <summary>
    /// Reads the statement revisions a dossier retains under the given identities, in one query.
    /// </summary>
    /// <param name="head">The current revision of the dossier.</param>
    /// <param name="revisionIds">Distinct statement revision identities.</param>
    /// <param name="cancellationToken">Cancels the query.</param>
    /// <returns>The retained revisions by identity; an identity the dossier does not retain is absent.</returns>
    Task<IReadOnlyDictionary<Guid, RetainedStatement>> FindStatementsAsync(ISavedDossier head, IReadOnlyCollection<Guid> revisionIds,
        CancellationToken cancellationToken);
}

/// <summary>
/// Stages dossier revisions after the caller has validated the plan.
/// </summary>
public interface IDossierRepository : IDossierQueries
{
    /// <summary>
    /// Stages a revision of a dossier, with the dossier itself when the plan has no head.
    /// </summary>
    /// <param name="shortKey">The workspace-relative key of the index, as the index holds it.</param>
    /// <param name="plan">What the use case decided to keep.</param>
    void Add(string shortKey, DossierRevisionPlan plan);

    /// <summary>
    /// Stages a revision that repeats every page link and source of its predecessor and attaches one more document.
    /// </summary>
    /// <param name="shortKey">The workspace-relative key of the index, as the index holds it.</param>
    /// <param name="head">The current revision of the dossier.</param>
    /// <param name="successor">The revision to stage.</param>
    /// <param name="cancellationToken">Cancels the queries that read what the predecessor pins.</param>
    /// <returns>Completion when the revision is staged.</returns>
    Task AddSuccessorAsync(string shortKey, ISavedDossier head, DossierSuccessor successor, CancellationToken cancellationToken);
}

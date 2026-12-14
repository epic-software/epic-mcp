using Epic.Index.Domain;

namespace Epic.Index;

/// <summary>
/// Reads one saved dossier revision through the pages, statements and sources it pins.
/// </summary>
/// <remarks>
/// A repository makes it inside a unit of work, and it reads inside that unit. Every read is bound to the dossier
/// and its index, so a stored pin cannot reach another subject. Not safe for concurrent use.
/// </remarks>
public interface ISavedDossier
{
    /// <summary>
    /// The identity and metadata of this revision as callers see it.
    /// </summary>
    DossierEntry Entry { get; }

    /// <summary>
    /// The executive summary of this revision. Empty when the dossier has none yet.
    /// </summary>
    string ExecutiveSummary { get; }

    /// <summary>
    /// The place of this revision among the revisions of its dossier, starting at 1.
    /// </summary>
    int Sequence { get; }

    /// <summary>
    /// The hash of the request that saved this revision.
    /// </summary>
    string RequestHash { get; }

    /// <summary>
    /// Reads the entry page pinned by this revision.
    /// </summary>
    /// <param name="cancellationToken">Cancels the query.</param>
    /// <returns>The page with its unexpanded Markdown and statement placements.</returns>
    Task<DossierPageSnapshot> MainPageAsync(CancellationToken cancellationToken);

    /// <summary>
    /// Reads one page at the revision this dossier revision pins, whether it is the entry page or a subpage.
    /// </summary>
    /// <param name="pageId">The page identity, independent of its revisions.</param>
    /// <param name="cancellationToken">Cancels the query.</param>
    /// <returns>The page with its unexpanded Markdown and statement placements.</returns>
    /// <exception cref="IndexNotFoundException">This revision does not pin the page.</exception>
    Task<DossierPageSnapshot> PageAsync(Guid pageId, CancellationToken cancellationToken);

    /// <summary>
    /// Lists the navigation map in saved order without loading page bodies.
    /// </summary>
    /// <param name="cancellationToken">Cancels the query.</param>
    /// <returns>One link per subpage.</returns>
    Task<DossierLink[]> LinksAsync(CancellationToken cancellationToken);

    /// <summary>
    /// Lists the uploads attached to this revision, ordered by filename.
    /// </summary>
    /// <param name="cancellationToken">Cancels the query.</param>
    /// <returns>One entry per attached document, with its byte count and digest.</returns>
    Task<DossierSource[]> SourcesAsync(CancellationToken cancellationToken);

    /// <summary>
    /// Tells whether this revision attaches a document.
    /// </summary>
    /// <param name="documentId">The document identity within the index.</param>
    /// <param name="cancellationToken">Cancels the query.</param>
    /// <returns>True when the document is a source of this revision.</returns>
    Task<bool> AttachesAsync(DocumentId documentId, CancellationToken cancellationToken);

    /// <summary>
    /// Reads the statement revisions embedded by the given pages, in first-use order.
    /// </summary>
    /// <param name="pages">Pages of this revision.</param>
    /// <param name="cancellationToken">Cancels the query.</param>
    /// <returns>Each embedded statement revision once; empty when no page embeds a statement.</returns>
    /// <exception cref="IndexStorageException">A page embeds a statement revision the dossier does not retain.</exception>
    Task<DossierStatementDraft[]> StatementsAsync(IEnumerable<DossierPageSnapshot> pages, CancellationToken cancellationToken);

    /// <summary>
    /// Reads the complete composition of this revision as a draft, with what it tells of its sources.
    /// </summary>
    /// <param name="cancellationToken">Cancels the queries.</param>
    /// <returns>The draft, whose expected revision is this one, and its sources by filename.</returns>
    Task<(DossierDraft Draft, DossierSource[] Sources)> DraftAsync(CancellationToken cancellationToken);

    /// <summary>
    /// Reads the revisions at or below this one for the activity view, newest first, without page bodies.
    /// </summary>
    /// <param name="beforeSequence">An exclusive upper bound, or null to start at this revision.</param>
    /// <param name="limit">The largest number of revisions to return.</param>
    /// <param name="cancellationToken">Cancels the queries.</param>
    /// <returns>The revisions in descending sequence order; empty when the window lies before the first revision.</returns>
    Task<DossierActivitySnapshot[]> HistoryAsync(int? beforeSequence, int limit, CancellationToken cancellationToken);
}

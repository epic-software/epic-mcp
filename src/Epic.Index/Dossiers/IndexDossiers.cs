using System.Text;
using Epic.Index.Domain;

namespace Epic.Index;

/// <summary>
/// Admits and projects complete dossier compositions independently of catalog and summary operations.
/// </summary>
/// <param name="store">The dossier revision store.</param>
/// <param name="clock">Supplies the revision instant, or uses the system clock when omitted.</param>
public sealed partial class IndexDossiers(IDossierStore store, TimeProvider? clock = null) : IIndexDossiers
{
    /// <summary>
    /// Lists current dossier metadata without loading authored page bodies.
    /// </summary>
    /// <param name="workspaceId">The registered workspace that owns the index.</param>
    /// <param name="shortKey">The workspace-relative index key.</param>
    /// <param name="cancellationToken">Cancels the read.</param>
    /// <returns>One entry per dossier, by title.</returns>
    public Task<IReadOnlyList<DossierEntry>> ListDossiersAsync(Guid workspaceId, string shortKey, CancellationToken cancellationToken) =>
        store.ListDossiersAsync(workspaceId, shortKey, cancellationToken);

    /// <summary>
    /// Validates a complete composition and commits it against its expected current revision.
    /// </summary>
    /// <param name="workspaceId">The registered workspace that owns the index.</param>
    /// <param name="shortKey">The workspace-relative index key.</param>
    /// <param name="draft">A complete composition with distinct page identities and an acyclic parent map.</param>
    /// <param name="cancellationToken">Cancels before admission and during storage operations.</param>
    /// <returns>The saved revision, or its previous result for the same revision ID and normalized request hash.</returns>
    /// <exception cref="IndexRuleException">Required metadata, identities, source membership or embed placements are invalid.</exception>
    /// <exception cref="IndexNotFoundException">
    /// The index does not exist, or the draft expects a revision of a dossier that the index does not hold.
    /// </exception>
    /// <exception cref="IndexConflictException">Storage rejects a stale expected revision or a conflicting retry.</exception>
    /// <exception cref="OperationCanceledException">Cancellation is requested.</exception>
    /// <remarks>
    /// Null statement and embed arrays mean empty. Every supplied statement revision must be embedded;
    /// every cited upload must be attached. Titles, summary and reading guidance are trimmed.
    /// Source order is canonicalized before hashing. A changed draft requires a new revision ID.
    /// </remarks>
    public DossierEntry SaveDossier(Guid workspaceId, string shortKey, DossierDraft draft, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        DossierRevision revision = DossierMapping.ToDomain(draft, (clock ?? TimeProvider.System).GetUtcNow());
        string hash = IndexRequestFingerprint.Dossier(revision);
        return store.SaveDossier(workspaceId, shortKey, revision, hash, cancellationToken);
    }

    /// <inheritdoc/>
    Task<DossierEntry> IIndexDossiers.SaveDossierAsync(Guid workspaceId, string shortKey, DossierDraft draft, CancellationToken cancellationToken) =>
        SynchronousWork.CompleteAsync(() => SaveDossier(workspaceId, shortKey, draft, cancellationToken));

    /// <summary>
    /// Admits original Markdown and attaches it without changing the authored pages.
    /// </summary>
    /// <remarks>
    /// The storage transaction writes both payload and dossier revision. A null folder selects the default
    /// source folder. Reuse the upload revision ID only for the same request. A missing dossier summary
    /// must be supplied with the first attachment. Cancellation does not establish whether a commit occurred;
    /// use the same revision ID when retrying an uncertain result. The content is given once, as base64 bytes or as
    /// text stored as UTF-8 without a byte order mark; both pass the same admission rules.
    /// </remarks>
    /// <param name="workspaceId">The owning workspace.</param>
    /// <param name="shortKey">The workspace-relative index key.</param>
    /// <param name="dossierId">The dossier that attaches the upload.</param>
    /// <param name="uploadRevisionId">The identity of the revision that attaches the upload; reused only to retry.</param>
    /// <param name="folderId">The destination folder, or null for the default source folder.</param>
    /// <param name="fileName">A Windows-safe filename ending in <c>.md</c>.</param>
    /// <param name="contentBase64">The file bytes, base64-encoded; null when <paramref name="contentText"/> is given.</param>
    /// <param name="contentText">The file content as text; null when <paramref name="contentBase64"/> is given.</param>
    /// <param name="title">The document title, or null to use the filename without its extension.</param>
    /// <param name="executiveSummary">The dossier summary, required when the dossier has none.</param>
    /// <param name="cancellationToken">Cancels before and during storage.</param>
    /// <returns>The new dossier revision, or the earlier one for an identical retry.</returns>
    /// <exception cref="IndexRuleException">The identities, filename, title or content are invalid, or both or neither content forms are given.</exception>
    /// <exception cref="UploadDestinationNotFoundException">The destination is unavailable and the exact upload did not commit.</exception>
    /// <exception cref="UploadConflictException">The store ruled out a replay and the upload conflicts with retained state.</exception>
    public DossierEntry UploadDossierSource(Guid workspaceId, string shortKey, Guid dossierId, Guid uploadRevisionId,
        Guid? folderId, string fileName, string? contentBase64, string? contentText, string? title, string? executiveSummary,
        CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        if (dossierId == Guid.Empty || uploadRevisionId == Guid.Empty)
        {
            throw new IndexRuleException("Supply valid dossier and upload revision identities.");
        }

        var bytes = MarkdownContent.DecodeUpload(contentBase64, contentText);
        var document = MarkdownDocument.Admit(DocumentId.New(), fileName, bytes.Length, title, null);
        var summary = string.IsNullOrWhiteSpace(executiveSummary) ? null : executiveSummary.Trim();
        return store.UploadDossierSource(workspaceId, shortKey, dossierId, uploadRevisionId, folderId, document, bytes, summary, cancellationToken)
            .GetCommitted();
    }

    /// <inheritdoc/>
    Task<DossierEntry> IIndexDossiers.UploadDossierSourceAsync(Guid workspaceId, string shortKey, Guid dossierId, Guid uploadRevisionId,
        Guid? folderId, string fileName, string? contentBase64, string? contentText, string? title, string? executiveSummary,
        CancellationToken cancellationToken) =>
        SynchronousWork.CompleteAsync(() => UploadDossierSource(workspaceId, shortKey, dossierId, uploadRevisionId, folderId, fileName,
            contentBase64, contentText, title, executiveSummary, cancellationToken));

    /// <summary>
    /// Reads the selected saved composition and expands the main page's pinned statement Markdown.
    /// </summary>
    /// <param name="workspaceId">The owning workspace.</param>
    /// <param name="shortKey">The workspace-relative index key.</param>
    /// <param name="dossierId">The dossier to read.</param>
    /// <param name="revisionId">The saved revision, or null for the current revision.</param>
    /// <param name="cancellationToken">Cancels the read.</param>
    /// <returns>The main page and navigation metadata pinned to the returned dossier revision.</returns>
    public async Task<DossierRead> ReadDossierAsync(Guid workspaceId, string shortKey, Guid dossierId, Guid? revisionId,
        CancellationToken cancellationToken)
    {
        DossierOutline outline = await store.ReadDossierAsync(workspaceId, shortKey, dossierId, revisionId, cancellationToken).ConfigureAwait(false);
        return new(outline.Dossier, outline.ExecutiveSummary, RenderPage(outline.MainPage, outline.Statements), outline.Subpages, outline.Sources);
    }

    /// <summary>
    /// Reads one page from a saved composition and expands its pinned statement Markdown.
    /// </summary>
    /// <param name="workspaceId">The owning workspace.</param>
    /// <param name="shortKey">The workspace-relative index key.</param>
    /// <param name="dossierId">The dossier that owns the page.</param>
    /// <param name="revisionId">The saved revision that pins the page.</param>
    /// <param name="pageId">The page to read, the main page or a subpage.</param>
    /// <param name="cancellationToken">Cancels the read.</param>
    /// <returns>The page with its statements expanded.</returns>
    public async Task<DossierPageRead> ReadDossierPageAsync(Guid workspaceId, string shortKey, Guid dossierId, Guid revisionId, Guid pageId,
        CancellationToken cancellationToken)
    {
        (DossierPageSnapshot page, DossierStatementDraft[] statements) =
            await store.ReadDossierPageAsync(workspaceId, shortKey, dossierId, revisionId, pageId, cancellationToken).ConfigureAwait(false);
        return RenderPage(page, statements);
    }

    /// <summary>
    /// Decodes a verified upload only when it belongs to the selected saved composition.
    /// </summary>
    /// <param name="workspaceId">The owning workspace.</param>
    /// <param name="shortKey">The workspace-relative index key.</param>
    /// <param name="dossierId">The dossier that attaches the document.</param>
    /// <param name="revisionId">The saved revision that attaches the document.</param>
    /// <param name="documentId">The attached document.</param>
    /// <param name="cancellationToken">Cancels the read.</param>
    /// <returns>The Markdown text without a leading byte order mark.</returns>
    public async Task<string> ReadDossierSourceAsync(Guid workspaceId, string shortKey, Guid dossierId, Guid revisionId, string documentId,
        CancellationToken cancellationToken) =>
        MarkdownContent.Decode(await store.ReadDossierSourceAsync(workspaceId, shortKey, dossierId, revisionId, IndexDocuments.AdmitId(documentId),
            cancellationToken).ConfigureAwait(false));

    /// <summary>
    /// Loads original Markdown and embed offsets for editing without duplicating expanded claims.
    /// </summary>
    /// <param name="workspaceId">The owning workspace.</param>
    /// <param name="shortKey">The workspace-relative index key.</param>
    /// <param name="dossierId">The dossier to edit.</param>
    /// <param name="cancellationToken">Cancels the read.</param>
    /// <returns>The current composition as a draft.</returns>
    public Task<DossierDraft> EditDossierAsync(Guid workspaceId, string shortKey, Guid dossierId, CancellationToken cancellationToken) =>
        store.EditDossierAsync(workspaceId, shortKey, dossierId, cancellationToken);

    private static DossierPageRead RenderPage(DossierPageSnapshot page, DossierStatementDraft[] statements)
    {
        Dictionary<Guid, DossierStatementDraft> claims = statements.ToDictionary(statement => statement.RevisionId);
        var markdown = new StringBuilder();
        var cursor = 0;
        foreach (DossierEmbedDraft embed in page.Embeds)
        {
            markdown.Append(page.Markdown, cursor, embed.Offset - cursor).Append(claims[embed.StatementRevisionId].Markdown);
            cursor = embed.Offset;
        }
        markdown.Append(page.Markdown, cursor, page.Markdown.Length - cursor);
        return new(page.Id, page.RevisionId, page.Title, markdown.ToString(), statements);
    }
}

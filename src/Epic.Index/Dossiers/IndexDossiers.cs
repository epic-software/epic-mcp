using System.Text;
using Epic.Index.Domain;
using Epic.Index.Lists;

namespace Epic.Index;

/// <summary>
/// Admits and projects complete dossier compositions independently of catalog and summary operations.
/// </summary>
/// <remarks>
/// <para>
/// The rules of a save are applied here, on what the storage retains: <see cref="DossierSaveRules"/>,
/// <see cref="DossierSourceRules"/>, <see cref="DossierCitations"/> and <see cref="DocumentAdmission"/>. The storage
/// answers the queries of one unit of work and keeps what the unit stages.
/// </para>
/// <para>
/// No unit of work waits for the bytes of a document. A save reads the documents its statements quote after a
/// consistent read ended and before its write begins. That is safe because a document never changes and nothing
/// removes one: what the read found still holds when the write commits.
/// </para>
/// </remarks>
/// <param name="work">Runs each read and each write as one unit on the storage.</param>
/// <param name="payloads">Keeps and reads the bytes of documents.</param>
/// <param name="clock">Supplies the instant of a revision, or uses the system clock when omitted.</param>
/// <param name="actor">Names the account that makes the writes, or is omitted when the host knows none.</param>
public sealed partial class IndexDossiers(IIndexUnitOfWork work, IDocumentPayloads payloads, TimeProvider? clock = null,
    IIndexActor? actor = null) : IIndexDossiers, IIndexRevisionLookup
{
    private readonly TimeProvider _clock = clock ?? TimeProvider.System;

    /// <inheritdoc />
    public Task<IReadOnlySet<DossierVersion>> RetainedAsync(IndexDestination index, IReadOnlyCollection<DossierVersion> versions,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(index);
        ArgumentNullException.ThrowIfNull(versions);
        return work.ReadAsync(ScopeOf(index.WorkspaceId), async session =>
        {
            IndexEntry retained = await IndexCatalogs.RequireAsync(session, index.ShortKey, cancellationToken).ConfigureAwait(false);
            return await session.Dossiers.RetainedAsync(retained.ShortKey, versions, cancellationToken).ConfigureAwait(false);
        }, cancellationToken);
    }

    /// <summary>
    /// Lists current dossier metadata without loading authored page bodies.
    /// </summary>
    /// <param name="workspaceId">The registered workspace that owns the index.</param>
    /// <param name="shortKey">The workspace-relative index key.</param>
    /// <param name="cancellationToken">Cancels the read.</param>
    /// <returns>One entry per dossier, by title.</returns>
    /// <remarks>An index that does not exist is refused, as it is for a list of its sources. An empty list says that it holds no dossier.</remarks>
    public async Task<IReadOnlyList<DossierEntry>> ListDossiersAsync(Guid workspaceId, string shortKey, CancellationToken cancellationToken)
    {
        IReadOnlyList<DossierEntry> heads = await work.ReadAsync(ScopeOf(workspaceId), async session =>
        {
            IndexEntry index = await IndexCatalogs.RequireAsync(session, shortKey, cancellationToken).ConfigureAwait(false);
            return await session.Dossiers.ListHeadsAsync(index.ShortKey, cancellationToken).ConfigureAwait(false);
        }, cancellationToken).ConfigureAwait(false);
        return DossierEntry.InTitleOrder(heads.Select(ListEntryBounds.Project));
    }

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
    /// <para>
    /// Null statement and embed arrays mean empty. Every supplied statement revision must be embedded;
    /// every cited upload must be attached. Titles, summary and reading guidance are trimmed.
    /// Source order is canonicalized before hashing. A changed draft requires a new revision ID.
    /// </para>
    /// <para>
    /// Retained upload passages are checked with an ordinal substring match. Statement revisions stay immutable. The
    /// expected head is compared inside the write, so two saves of one dossier cannot both find it current. An
    /// identical replay returns before anything is staged, so no revision time is rewritten.
    /// </para>
    /// </remarks>
    public async Task<DossierEntry> SaveDossierAsync(Guid workspaceId, string shortKey, DossierDraft draft, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        DossierRevision revision = DossierMapping.ToDomain(draft, _clock.GetUtcNow());
        string hash = IndexRequestFingerprint.Dossier(revision);
        IndexScope scope = ScopeOf(workspaceId);
        IReadOnlyList<DocumentCitations> citations = DossierCitations.ByDocument(revision.Statements);

        string[] sourceIds = [.. revision.SourceIds.Select(static id => id.Value)];

        // On one consistent state: a repeat and a draft that no longer fits are answered, and the attached documents are found.
        (DossierEntry? replay, DossierSource[] attached) = await work.ReadAsync<(DossierEntry? Replay, DossierSource[] Attached)>(scope, async session =>
        {
            await IndexCatalogs.RequireAsync(session, shortKey, cancellationToken).ConfigureAwait(false);
            if ((await DecideSaveAsync(session, shortKey, revision, hash, cancellationToken).ConfigureAwait(false)).Replay is { } earlier)
            {
                return (earlier, []);
            }

            DossierSaveRules.RequireBounds(revision);
            return (null, await session.Documents.ForDossierAsync(shortKey, sourceIds, cancellationToken).ConfigureAwait(false));
        }, cancellationToken).ConfigureAwait(false);
        if (replay is not null)
        {
            cancellationToken.ThrowIfCancellationRequested();
            return replay;
        }

        // Outside every unit: first what the draft itself decides, the documents it names and its size, and then the bytes of
        // the quoted documents. Every cited document is attached, so an absent one breaks a rule.
        Dictionary<string, DossierSource> documents = attached.ToDictionary(static source => source.Id, StringComparer.Ordinal);
        foreach (DocumentCitations absent in citations.Where(cited => !documents.ContainsKey(cited.Document.Value)))
        {
            DossierCitations.RequireQuoted(absent, markdown: null, cancellationToken);
        }

        DossierSaveRules.RequireSources(sourceIds, attached);
        DossierAnswerBounds.RequireFits(revision, attached, cancellationToken);
        foreach (DocumentCitations cited in citations)
        {
            cancellationToken.ThrowIfCancellationRequested();
            DossierSource document = documents[cited.Document.Value];
            var reference = new PayloadReference(scope.WorkspaceId, shortKey, document.Id, document.Digest, document.Size);
            string markdown = Encoding.UTF8.GetString(await IndexDocuments.ReadVerifiedAsync(payloads, reference, cancellationToken)
                .ConfigureAwait(false));
            DossierCitations.RequireQuoted(cited, markdown, cancellationToken);
        }

        return await work.WriteAsync<DossierEntry>(scope,
            $"The Index commit could not be confirmed. Read dossier revision {revision.RevisionId} or retry the same draft.", async session =>
            {
                IndexEntry index = await IndexCatalogs.RequireAsync(session, shortKey, cancellationToken).ConfigureAwait(false);
                (DossierEntry? repeated, ISavedDossier? head) =
                    await DecideSaveAsync(session, index.ShortKey, revision, hash, cancellationToken).ConfigureAwait(false);
                if (repeated is not null)
                {
                    cancellationToken.ThrowIfCancellationRequested();
                    return new(repeated, HasWrite: false);
                }

                // The size was judged on these same documents before the write: a document never changes.
                DossierSaveRules.RequireSources(sourceIds,
                    await session.Documents.ForDossierAsync(index.ShortKey, sourceIds, cancellationToken).ConfigureAwait(false));

                session.Dossiers.Add(index.ShortKey, await PlanAsync(session, revision, head, hash, cancellationToken).ConfigureAwait(false));
                cancellationToken.ThrowIfCancellationRequested();
                Dossier subject = revision.Dossier;
                return new(new DossierEntry(subject.Id, revision.RevisionId, subject.Title, subject.Description), HasWrite: true);
            }, cancellationToken).ConfigureAwait(false);
    }

    /// <summary>
    /// Admits original Markdown and attaches it without changing the authored pages.
    /// </summary>
    /// <remarks>
    /// The write commits both the document and the dossier revision. A null folder selects the default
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
    public async Task<DossierEntry> UploadDossierSourceAsync(Guid workspaceId, string shortKey, Guid dossierId, Guid uploadRevisionId,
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
        var source = new SourceUpload(shortKey, dossierId, uploadRevisionId,
            folderId is { } chosen ? new FolderChoice.ById(chosen) : new FolderChoice.Named(DossierSourceRules.DefaultFolder, MakeWhenMissing: true),
            document, bytes, IndexRequestFingerprint.Digest(bytes), string.IsNullOrWhiteSpace(executiveSummary) ? null : executiveSummary.Trim());
        var requestHash = IndexRequestFingerprint.DossierSource(folderId, document, source.Digest, source.ExecutiveSummary);
        IndexScope scope = ScopeOf(workspaceId);

        // Decided first on a consistent state, so a repeat and a refusal keep no bytes.
        UploadStoreResult<DossierEntry>? settled = await work.ReadAsync<UploadStoreResult<DossierEntry>?>(scope, async session =>
        {
            SourceDecision decision = await DecideSourceAsync(session, source, requestHash, cancellationToken).ConfigureAwait(false);
            if (decision.Settled is not null)
            {
                return decision.Settled;
            }

            if ((await DocumentStager.DecideAsync(session, shortKey, source.Folder, document, source.Digest, cancellationToken)
                    .ConfigureAwait(false)).ToUploadRejection() is { } refusal)
            {
                return new UploadStoreResult<DossierEntry>.Refused(refusal);
            }

            await RequireFitsAsync(decision.Head!, source, decision.Summary!, cancellationToken).ConfigureAwait(false);
            return null;
        }, cancellationToken).ConfigureAwait(false);
        if (settled is not null)
        {
            return settled.GetCommitted();
        }

        await payloads.KeepAsync(IndexDocuments.ReferenceOf(scope, shortKey, document, source.Digest), bytes, cancellationToken)
            .ConfigureAwait(false);
        UploadStoreResult<DossierEntry> result = await work.WriteAsync<UploadStoreResult<DossierEntry>>(scope,
            $"The Index commit could not be confirmed. Retry dossier {dossierId} source upload with revision {uploadRevisionId} and the same request.",
            async session =>
            {
                SourceDecision decision = await DecideSourceAsync(session, source, requestHash, cancellationToken).ConfigureAwait(false);
                if (decision.Settled is not null)
                {
                    return new(decision.Settled, HasWrite: false);
                }

                ISavedDossier head = decision.Head!;
                if ((await DocumentStager.StageAsync(session, shortKey, source.Folder, document, bytes, source.Digest, cancellationToken)
                        .ConfigureAwait(false)).ToUploadRejection() is { } refusal)
                {
                    return new(new UploadStoreResult<DossierEntry>.Refused(refusal), HasWrite: false);
                }

                await RequireFitsAsync(head, source, decision.Summary!, cancellationToken).ConfigureAwait(false);

                // The new revision repeats every pin of its predecessor and attaches the upload.
                await session.Dossiers.AddSuccessorAsync(shortKey, head, new(uploadRevisionId, decision.Summary!, requestHash,
                    _clock.GetUtcNow(), document.Id.Value), cancellationToken).ConfigureAwait(false);
                cancellationToken.ThrowIfCancellationRequested();
                return new(new UploadStoreResult<DossierEntry>.Committed(head.Entry with { RevisionId = uploadRevisionId }), HasWrite: true);
            }, cancellationToken).ConfigureAwait(false);
        return result.GetCommitted();
    }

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
        (DossierEntry entry, string summary, DossierPageSnapshot main, DossierLink[] subpages, DossierSource[] sources,
            DossierStatementDraft[] statements) = await work.ReadAsync(ScopeOf(workspaceId), async session =>
            {
                ISavedDossier saved = await RequireSavedAsync(session, shortKey, dossierId, revisionId, cancellationToken).ConfigureAwait(false);
                DossierPageSnapshot main = await saved.MainPageAsync(cancellationToken).ConfigureAwait(false);
                return (saved.Entry, saved.ExecutiveSummary, main,
                    await saved.LinksAsync(cancellationToken).ConfigureAwait(false),
                    await saved.SourcesAsync(cancellationToken).ConfigureAwait(false),
                    await saved.StatementsAsync([main], cancellationToken).ConfigureAwait(false));
            }, cancellationToken).ConfigureAwait(false);
        return new(entry, summary, DossierAnswerBounds.RenderPage(main, statements), subpages, sources);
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
        (DossierPageSnapshot page, DossierStatementDraft[] statements) = await work.ReadAsync(ScopeOf(workspaceId), async session =>
        {
            ISavedDossier saved = await RequireSavedAsync(session, shortKey, dossierId, revisionId, cancellationToken).ConfigureAwait(false);
            DossierPageSnapshot page = await saved.PageAsync(pageId, cancellationToken).ConfigureAwait(false);
            return (page, await saved.StatementsAsync([page], cancellationToken).ConfigureAwait(false));
        }, cancellationToken).ConfigureAwait(false);
        return DossierAnswerBounds.RenderPage(page, statements);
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
    /// <exception cref="IndexNotFoundException">The index holds no such revision, or the revision does not attach the document.</exception>
    /// <exception cref="IndexStorageException">The stored bytes are missing or no longer match the upload.</exception>
    public async Task<string> ReadDossierSourceAsync(Guid workspaceId, string shortKey, Guid dossierId, Guid revisionId, string documentId,
        CancellationToken cancellationToken)
    {
        DocumentId id = IndexDocuments.AdmitId(documentId);
        IndexScope scope = ScopeOf(workspaceId);
        PayloadReference reference = await work.ReadAsync(scope, async session =>
        {
            ISavedDossier saved = await RequireSavedAsync(session, shortKey, dossierId, revisionId, cancellationToken).ConfigureAwait(false);
            if (!await saved.AttachesAsync(id, cancellationToken).ConfigureAwait(false))
            {
                throw new IndexNotFoundException("This source is unavailable in the saved dossier revision.");
            }

            return PayloadReference.Of(scope, shortKey, await session.Documents.FindAsync(shortKey, id.Value, cancellationToken)
                .ConfigureAwait(false) ?? throw new IndexNotFoundException(DocumentAdmission.Unavailable));
        }, cancellationToken).ConfigureAwait(false);
        return MarkdownContent.Decode(await IndexDocuments.ReadVerifiedAsync(payloads, reference, cancellationToken).ConfigureAwait(false));
    }

    /// <summary>
    /// Loads original Markdown and embed offsets for editing without duplicating expanded claims.
    /// </summary>
    /// <param name="workspaceId">The owning workspace.</param>
    /// <param name="shortKey">The workspace-relative index key.</param>
    /// <param name="dossierId">The dossier to edit.</param>
    /// <param name="cancellationToken">Cancels the read.</param>
    /// <returns>The current composition as a draft.</returns>
    public Task<DossierDraft> EditDossierAsync(Guid workspaceId, string shortKey, Guid dossierId, CancellationToken cancellationToken) =>
        work.ReadAsync(ScopeOf(workspaceId), async session =>
        {
            ISavedDossier saved = await RequireSavedAsync(session, shortKey, dossierId, null, cancellationToken).ConfigureAwait(false);
            return (await saved.DraftAsync(cancellationToken).ConfigureAwait(false)).Draft;
        }, cancellationToken);

    // The scope of a unit of work: the workspace, and the account on whose behalf it writes.
    private IndexScope ScopeOf(Guid workspaceId) => new(workspaceId, actor?.Current);

    // The revisions of the activity view at or below the current revision, newest first.
    private Task<DossierActivitySnapshot[]> ReadActivityAsync(Guid workspaceId, string shortKey, Guid dossierId, int? beforeSequence, int limit,
        CancellationToken cancellationToken) =>
        work.ReadAsync(ScopeOf(workspaceId), async session =>
        {
            ISavedDossier head = await RequireSavedAsync(session, shortKey, dossierId, null, cancellationToken).ConfigureAwait(false);
            return await head.HistoryAsync(beforeSequence, limit, cancellationToken).ConfigureAwait(false);
        }, cancellationToken);

    private static async Task<ISavedDossier> RequireSavedAsync(IIndexReadSession session, string shortKey, Guid dossierId, Guid? revisionId,
        CancellationToken cancellationToken) =>
        await session.Dossiers.FindAsync(shortKey, dossierId, revisionId, cancellationToken).ConfigureAwait(false)
        ?? throw new IndexNotFoundException(DossierSaveRules.UnavailableRevision);

    // What the retained state settles for a save: the earlier result of the same request, or the head the save follows.
    private static async Task<(DossierEntry? Replay, ISavedDossier? Head)> DecideSaveAsync(IIndexReadSession session, string shortKey,
        DossierRevision revision, string requestHash, CancellationToken cancellationToken)
    {
        Guid dossierId = revision.Dossier.Id;
        IDossierQueries dossiers = session.Dossiers;
        ISavedDossier? same = await dossiers.FindAsync(shortKey, dossierId, revision.RevisionId, cancellationToken).ConfigureAwait(false);
        bool used = same is null && await dossiers.IsRevisionUsedAsync(revision.RevisionId, cancellationToken).ConfigureAwait(false);
        switch (DossierSaveRules.Replay(same?.RequestHash, used, requestHash,
            retained => IndexRequestFingerprint.MatchesUnversionedDossier(retained, revision)))
        {
            case DossierReplay.Conflict:
                throw new IndexConflictException("This dossier revision ID was already used for a different draft.");
            case DossierReplay.Repeat:
                return (same!.Entry, null);
        }

        ISavedDossier? head = await dossiers.FindAsync(shortKey, dossierId, null, cancellationToken).ConfigureAwait(false);
        bool elsewhere = head is null && await dossiers.IsDossierUsedAsync(dossierId, cancellationToken).ConfigureAwait(false);
        DossierSaveRules.RequireHead(dossierId, revision.ExpectedRevisionId, head?.Entry.RevisionId, elsewhere);
        return (null, head);
    }

    // Decides, inside the write, which statements and page revisions the save keeps and which retained ones it pins again.
    private static async Task<DossierRevisionPlan> PlanAsync(IIndexReadSession session, DossierRevision revision, ISavedDossier? head,
        string requestHash, CancellationToken cancellationToken)
    {
        IDossierQueries dossiers = session.Dossiers;
        IReadOnlyDictionary<Guid, RetainedStatement> retained = head is null || revision.Statements.IsEmpty
            ? new Dictionary<Guid, RetainedStatement>()
            : await dossiers.FindStatementsAsync(head, [.. revision.Statements.Select(static statement => statement.RevisionId)],
                cancellationToken).ConfigureAwait(false);
        IReadOnlyList<StatementRevision> added = DossierSaveRules.NewStatements(revision.Statements, retained);

        // An unchanged page keeps the revision the dossier retains. Only a page of this dossier can have one.
        Guid dossierId = revision.Dossier.Id;
        DossierPage[] pages = [revision.MainPage, .. revision.Subpages.Select(static link => link.Page)];
        IReadOnlyDictionary<Guid, Guid> owners =
            await dossiers.FindPageOwnersAsync([.. pages.Select(static page => page.Id)], cancellationToken).ConfigureAwait(false);
        DossierPage[] own = head is null ? [] : [.. pages.Where(page => owners.TryGetValue(page.Id, out Guid owner) && owner == dossierId)];
        IReadOnlyDictionary<Guid, Guid> unchanged = head is null || own.Length == 0
            ? new Dictionary<Guid, Guid>()
            : await dossiers.FindUnchangedPagesAsync(head, own, cancellationToken).ConfigureAwait(false);
        DossierPagePin[] pins = [.. pages.Select(page => DossierSaveRules.Pin(page, dossierId,
            owners.TryGetValue(page.Id, out Guid owner) ? owner : null,
            unchanged.TryGetValue(page.Id, out Guid retainedRevision) ? retainedRevision : null))];
        return new(revision, head, requestHash, added, pins[0], pins[1..]);
    }

    // What the retained state settles for a source upload before its document is judged.
    private static async Task<SourceDecision> DecideSourceAsync(IIndexReadSession session, SourceUpload source, string requestHash,
        CancellationToken cancellationToken)
    {
        IDossierQueries dossiers = session.Dossiers;
        ISavedDossier? same = await dossiers.FindAsync(source.ShortKey, source.DossierId, source.RevisionId, cancellationToken).ConfigureAwait(false);
        bool used = same is null && await dossiers.IsRevisionUsedAsync(source.RevisionId, cancellationToken).ConfigureAwait(false);
        switch (DossierSaveRules.Replay(same?.RequestHash, used, requestHash))
        {
            case DossierReplay.Conflict:
                return Refuse(new UploadRejection.Conflict("This dossier revision ID was already used for a different request."));
            case DossierReplay.Repeat:
                return new(new UploadStoreResult<DossierEntry>.Committed(same!.Entry), null, null);
        }

        if (await dossiers.FindAsync(source.ShortKey, source.DossierId, null, cancellationToken).ConfigureAwait(false) is not { } head)
        {
            return Refuse(new UploadRejection.DestinationMissing("This dossier is unavailable in the selected index."));
        }

        return DossierSourceRules.RefusalOfSummary(head.ExecutiveSummary, source.ExecutiveSummary) is { } refusal
            ? Refuse(refusal)
            : new(null, head, DossierSourceRules.SummaryAfter(head.ExecutiveSummary, source.ExecutiveSummary));

        static SourceDecision Refuse(UploadRejection reason) => new(new UploadStoreResult<DossierEntry>.Refused(reason), null, null);
    }

    // The revision that attaches the upload must fit in one answer, as every saved revision does.
    private static async Task RequireFitsAsync(ISavedDossier head, SourceUpload source, string summary, CancellationToken cancellationToken)
    {
        (DossierDraft draft, DossierSource[] sources) = await head.DraftAsync(cancellationToken).ConfigureAwait(false);
        MarkdownDocument document = source.Document;
        DossierAnswerBounds.RequireFits(draft with
        {
            RevisionId = source.RevisionId,
            ExecutiveSummary = summary,
            SourceIds = [.. draft.SourceIds, document.Id.Value]
        }, [.. sources, new(document.Id.Value, document.OriginalFileName, document.Size, source.Digest)], cancellationToken);
    }

    // One admitted source upload, as the steps of its use case pass it on.
    private sealed record SourceUpload(string ShortKey, Guid DossierId, Guid RevisionId, FolderChoice Folder, MarkdownDocument Document,
        byte[] Bytes, string Digest, string? ExecutiveSummary);

    // Either the answer the retained state settles, or the head the upload follows with the summary its revision gets.
    private sealed record SourceDecision(UploadStoreResult<DossierEntry>? Settled, ISavedDossier? Head, string? Summary);
}

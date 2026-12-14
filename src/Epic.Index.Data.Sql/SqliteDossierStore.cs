using System.Text;
using Epic.Index;
using Epic.Index.Data.Sql.Extensions;
using Epic.Index.Data.Sql.Rows;
using Epic.Index.Data.Sql.Stores;
using Epic.Index.Domain;
using Epic.Infra.Sqlite;
using Epic.Workspace.Contracts;
using Microsoft.EntityFrameworkCore;

namespace Epic.Index.Data.Sql;

/// <summary>
/// Persists complete dossier compositions as immutable revisions and reads them back through their pins.
/// </summary>
/// <param name="factory">Creates a context for each operation.</param>
/// <param name="catalog">Resolves the workspaces this host may serve.</param>
/// <param name="clock">Supplies the instant of a revision created by a source upload.</param>
internal sealed class SqliteDossierStore(IDbContextFactory<IndexDbContext> factory, IWorkspaceCatalogQueryService catalog, TimeProvider clock) : IDossierStore
{
    private readonly SqliteUnitOfWork<IndexDbContext> _work = new(factory, QueryTrackingBehavior.NoTracking);

    private const string DefaultSourceFolder = "Dossier sources";
    private const string UnavailableRevision = "This dossier revision is unavailable in the selected index.";

    // A refusal names enough documents to correct a draft by, and not a list as long as the draft makes it.
    private const int MaximumNamed = 8;

    /// <inheritdoc/>
    /// <remarks>An index that does not exist is refused, as it is for a list of its sources. An empty list says that it holds no dossier.</remarks>
    public async Task<IReadOnlyList<DossierEntry>> ListDossiersAsync(Guid workspaceId, string shortKey, CancellationToken cancellationToken) =>
        await _work.ReadAsync(async db =>
        {
            Guid workspace = catalog.RequireWorkspace(workspaceId, cancellationToken);
            return await new IndexStore(db).ExistsAsync(workspace, shortKey, cancellationToken).ConfigureAwait(false)
                ? await new DossierRevisionStore(db, new DocumentStore(db)).ListHeadsAsync(workspace, shortKey, cancellationToken).ConfigureAwait(false)
                : throw new IndexNotFoundException(IndexStore.Unavailable);
        }, IndexStorageFailures.Translate, cancellationToken).ConfigureAwait(false);

    /// <inheritdoc/>
    /// <remarks>
    /// Requires a domain-admitted composition and its normalized request hash. Checks retained upload passages with an
    /// ordinal substring match, keeps statement revisions immutable and compares the expected head, all under one
    /// writer lock. An identical replay returns before anything is staged, so no revision time is rewritten. A draft
    /// that expects a revision of a dossier that is not in the index is not found and no conflict: the same dossier ID
    /// can be in another storage, which this store does not know.
    /// </remarks>
    public DossierEntry SaveDossier(Guid workspaceId, string shortKey, DossierRevision revision, string requestHash,
        CancellationToken cancellationToken) =>
        _work.Write<DossierEntry>(db =>
        {
            Guid workspace = catalog.RequireWorkspace(workspaceId, cancellationToken);
            if (!new IndexStore(db).Exists(workspace, shortKey))
            {
                throw new IndexNotFoundException(IndexStore.Unavailable);
            }

            Dossier subject = revision.Dossier;
            var documents = new DocumentStore(db);
            var revisions = new DossierRevisionStore(db, documents);
            (DossierEntry? replay, bool conflictingRequest) = revisions.FindReplay(workspace, shortKey, subject.Id,
                revision.RevisionId, requestHash, retained => IndexRequestFingerprint.MatchesUnversionedDossier(retained, revision));
            if (conflictingRequest)
            {
                throw new IndexConflictException("This dossier revision ID was already used for a different draft.");
            }

            if (replay is not null)
            {
                cancellationToken.ThrowIfCancellationRequested();
                return new(replay, HasWrite: false);
            }

            SavedDossier? head = revisions.Find(workspace, shortKey, subject.Id, null);
            Guid dossierRowId;
            if (head is null)
            {
                // A dossier that is not here did not change. Its draft was read somewhere else, or the dossier is new.
                bool elsewhere = revisions.IsDossierUsed(workspace, subject.Id);
                if (revision.ExpectedRevisionId is not null)
                {
                    throw new IndexNotFoundException(elsewhere ? InAnotherIndex(subject.Id) : NotInThisStorage(subject.Id));
                }

                if (elsewhere)
                {
                    throw new IndexRuleException(InAnotherIndex(subject.Id));
                }

                dossierRowId = revisions.AddDossier(subject.Id, workspace, shortKey);
            }
            else
            {
                if (head.Entry.RevisionId != revision.ExpectedRevisionId)
                {
                    throw new IndexConflictException("The dossier changed. Reload its current revision before saving.");
                }

                dossierRowId = head.Revision.DossierRowId;
            }

            foreach (IGrouping<DocumentId, (Guid StatementId, SourceReference Source)> cited in CitationsByDocument(revision.Statements))
            {
                cancellationToken.ThrowIfCancellationRequested();
                // The draft refers to this document; the dossier it addresses was found, so an absent citation breaks a rule.
                var markdown = Encoding.UTF8.GetString(documents.Find(workspace, shortKey, cited.Key.Value)
                    ?? throw new IndexRuleException(
                        $"Statement {cited.First().StatementId} cites document {cited.Key.Value}, which is unavailable in this index."));
                foreach ((Guid statementId, SourceReference source) in cited)
                {
                    if (!markdown.Contains(source.ExactPassage, StringComparison.Ordinal))
                    {
                        throw new IndexRuleException($"Statement {statementId} quotes a passage that document {cited.Key.Value} does not hold. " +
                            "Quote the text of the document exactly, with its spaces and line endings.");
                    }
                }
            }

            var pins = new PinStore(db, head?.Revision, workspace);
            pins.Retain(dossierRowId, revision.Statements, revision.CreatedAt);
            Guid mainPage = pins.Pin(dossierRowId, revision.MainPage, revision.CreatedAt);
            Guid revisionRowId = revisions.AddRevision(revision, dossierRowId, workspace, mainPage, (head?.Revision.Sequence ?? 0) + 1, requestHash);
            for (var position = 0; position < revision.Subpages.Length; position++)
            {
                cancellationToken.ThrowIfCancellationRequested();
                DossierPageLink link = revision.Subpages[position];
                Guid page = pins.Pin(dossierRowId, link.Page, revision.CreatedAt);
                revisions.AddLink(link, revisionRowId, dossierRowId, position, page);
            }

            string[] sourceIds = revision.SourceIds.Select(id => id.Value).ToArray();
            if (documents.MissingAmong(workspace, shortKey, sourceIds) is { Length: > 0 } missing)
            {
                throw new IndexRuleException(
                    $"This index has no document {string.Join(", ", missing.Take(MaximumNamed))}. The sourceIds of a dossier name documents of its own index.");
            }

            revisions.AddSources(revisionRowId, workspace, shortKey, sourceIds);
            cancellationToken.ThrowIfCancellationRequested();
            return new(new DossierEntry(subject.Id, revision.RevisionId, subject.Title, subject.Description), HasWrite: true);
        }, (error, phase) => IndexStorageFailures.Translate(error, phase,
            $"The Index commit could not be confirmed. Read dossier revision {revision.RevisionId} or retry the same draft."), cancellationToken);

    /// <inheritdoc/>
    public Task<DossierOutline> ReadDossierAsync(Guid workspaceId, string shortKey, Guid dossierId, Guid? revisionId,
        CancellationToken cancellationToken) =>
        ReadSavedAsync(workspaceId, shortKey, dossierId, revisionId, async saved =>
        {
            DossierPageSnapshot main = await saved.MainPageAsync(cancellationToken).ConfigureAwait(false);
            return new DossierOutline(saved.Entry, saved.Revision.ExecutiveSummary, main,
                await saved.LinksAsync(cancellationToken).ConfigureAwait(false),
                await saved.SourcesAsync(cancellationToken).ConfigureAwait(false),
                await saved.StatementsAsync([main], cancellationToken).ConfigureAwait(false));
        }, cancellationToken);

    /// <inheritdoc/>
    public Task<DossierActivitySnapshot[]> ReadDossierActivityAsync(Guid workspaceId, string shortKey, Guid dossierId,
        int? beforeSequence, int limit, CancellationToken cancellationToken) =>
        _work.ReadAsync(async db =>
        {
            Guid workspace = catalog.RequireWorkspace(workspaceId, cancellationToken);
            var revisions = new DossierRevisionStore(db, new DocumentStore(db));
            SavedDossier head = await revisions.FindAsync(workspace, shortKey, dossierId, null, cancellationToken).ConfigureAwait(false)
                ?? throw new IndexNotFoundException(UnavailableRevision);
            DossierActivitySnapshot[] activity = await revisions.HistoryAsync(workspace, shortKey, head.Revision, beforeSequence, limit,
                cancellationToken).ConfigureAwait(false);
            return activity;
        }, IndexStorageFailures.Translate, cancellationToken);

    /// <inheritdoc/>
    public Task<(DossierPageSnapshot Page, DossierStatementDraft[] Statements)> ReadDossierPageAsync(Guid workspaceId, string shortKey,
        Guid dossierId, Guid revisionId, Guid pageId, CancellationToken cancellationToken) =>
        ReadSavedAsync(workspaceId, shortKey, dossierId, revisionId, async saved =>
        {
            DossierPageSnapshot page = await saved.PageAsync(pageId, cancellationToken).ConfigureAwait(false);
            return (page, await saved.StatementsAsync([page], cancellationToken).ConfigureAwait(false));
        }, cancellationToken);

    /// <inheritdoc/>
    public Task<byte[]> ReadDossierSourceAsync(Guid workspaceId, string shortKey, Guid dossierId, Guid revisionId, DocumentId documentId,
        CancellationToken cancellationToken) =>
        ReadSavedAsync(workspaceId, shortKey, dossierId, revisionId, saved => saved.SourceAsync(documentId, cancellationToken), cancellationToken);

    /// <inheritdoc/>
    /// <remarks>Callers must not mutate the request buffer during the operation.</remarks>
    public UploadStoreResult<DossierEntry> UploadDossierSource(Guid workspaceId, string shortKey, Guid dossierId, Guid uploadRevisionId,
        Guid? folderId, MarkdownDocument document, byte[] bytes, string? executiveSummary,
        CancellationToken cancellationToken) =>
        _work.Write<UploadStoreResult<DossierEntry>>(db =>
        {
            Guid workspace = catalog.RequireWorkspace(workspaceId, cancellationToken);
            var digest = IndexRequestFingerprint.Digest(bytes);
            var requestHash = IndexRequestFingerprint.DossierSource(folderId, document, digest, executiveSummary);
            var documents = new DocumentStore(db);
            var revisions = new DossierRevisionStore(db, documents);
            (DossierEntry? replay, bool conflictingRequest) =
                revisions.FindReplay(workspace, shortKey, dossierId, uploadRevisionId, requestHash);
            if (conflictingRequest)
            {
                return RefuseSource(new UploadRejection.Conflict("This dossier revision ID was already used for a different request."));
            }

            if (replay is not null)
            {
                return new(new UploadStoreResult<DossierEntry>.Committed(replay), HasWrite: false);
            }

            if (revisions.Find(workspace, shortKey, dossierId, null) is not { } head)
            {
                return RefuseSource(new UploadRejection.DestinationMissing("This dossier is unavailable in the selected index."));
            }

            DossierRevisionRow previous = head.Revision;
            var summary = previous.ExecutiveSummary;
            if (string.IsNullOrWhiteSpace(summary))
            {
                if (executiveSummary is null)
                {
                    return RefuseSource(new UploadRejection.Conflict("Add an executive summary to upload dossier sources."));
                }

                summary = executiveSummary;
            }
            else if (executiveSummary is not null && summary != executiveSummary)
            {
                return RefuseSource(new UploadRejection.Conflict("The dossier already has a different executive summary. Reopen it before uploading."));
            }

            FolderChoice destination = folderId is { } chosen
                ? new FolderChoice.ById(chosen)
                : new FolderChoice.Named(DefaultSourceFolder, MakeWhenMissing: true);
            if (documents.Stage(workspace, shortKey, destination, document, bytes, digest).ToUploadRejection() is { } refusal)
            {
                return RefuseSource(refusal);
            }

            // The new revision repeats every pin of its predecessor and attaches the upload.
            Guid revisionRowId = revisions.AddSuccessor(previous, uploadRevisionId, summary, requestHash, clock.GetUtcNow());
            revisions.AddSources(revisionRowId, workspace, shortKey, [document.Id.Value]);
            cancellationToken.ThrowIfCancellationRequested();
            return new(new UploadStoreResult<DossierEntry>.Committed(head.Entry with { RevisionId = uploadRevisionId }), HasWrite: true);
        }, (error, phase) => IndexStorageFailures.Translate(error, phase,
            $"The Index commit could not be confirmed. Retry dossier {dossierId} source upload with revision {uploadRevisionId} and the same request."), cancellationToken);

    private static SqliteWrite<UploadStoreResult<DossierEntry>> RefuseSource(UploadRejection reason) =>
        new(new UploadStoreResult<DossierEntry>.Refused(reason), HasWrite: false);

    /// <inheritdoc/>
    public Task<DossierDraft> EditDossierAsync(Guid workspaceId, string shortKey, Guid dossierId, CancellationToken cancellationToken) =>
        ReadSavedAsync(workspaceId, shortKey, dossierId, null, async saved =>
        {
            DossierEntry entry = saved.Entry;
            DossierPageSnapshot main = await saved.MainPageAsync(cancellationToken).ConfigureAwait(false);
            (DossierPageSnapshot Page, string WhenToRead, Guid? ParentPageId)[] subpages = await saved.SubpagesAsync(cancellationToken).ConfigureAwait(false);
            DossierSource[] sources = await saved.SourcesAsync(cancellationToken).ConfigureAwait(false);
            return new DossierDraft(dossierId, entry.RevisionId, entry.RevisionId, entry.Title, entry.Description,
                saved.Revision.ExecutiveSummary, Draft(main),
                subpages.Select(subpage => new DossierLinkDraft(Draft(subpage.Page), subpage.WhenToRead, subpage.ParentPageId)).ToArray(),
                sources.Select(source => source.Id).ToArray(),
                await saved.StatementsAsync([main, .. subpages.Select(subpage => subpage.Page)], cancellationToken).ConfigureAwait(false));
        }, cancellationToken);

    private Task<T> ReadSavedAsync<T>(Guid workspaceId, string shortKey, Guid dossierId, Guid? revisionId, Func<SavedDossier, Task<T>> read,
        CancellationToken cancellationToken) =>
        _work.ReadAsync(async db =>
        {
            var revisions = new DossierRevisionStore(db, new DocumentStore(db));
            SavedDossier saved = await revisions.FindAsync(catalog.RequireWorkspace(workspaceId, cancellationToken), shortKey, dossierId, revisionId,
                    cancellationToken).ConfigureAwait(false)
                ?? throw new IndexNotFoundException(UnavailableRevision);
            T result = await read(saved).ConfigureAwait(false);
            return result;
        }, IndexStorageFailures.Translate, cancellationToken);

    private static string NotInThisStorage(Guid dossierId) =>
        $"This storage has no dossier with the ID {dossierId} in this workspace. Save the draft to the storage it was read from, or leave out " +
        "expectedRevisionId to make the dossier here.";

    private static string InAnotherIndex(Guid dossierId) =>
        $"The dossier {dossierId} is in another index of this workspace. Save the draft to that index, or give it a new dossierId " +
        "and leave out expectedRevisionId to make a dossier here.";

    // The citations of uploaded documents with the statement that each belongs to, one group per cited document.
    private static IEnumerable<IGrouping<DocumentId, (Guid StatementId, SourceReference Source)>> CitationsByDocument(
        IEnumerable<StatementRevision> statements) =>
        statements.SelectMany(statement => statement.SourceReferences.Select(source => (statement.StatementId, Source: source)))
            .Where(citation => citation.Source.DocumentId is not null)
            .GroupBy(citation => citation.Source.DocumentId!);

    private static DossierPageDraft Draft(DossierPageSnapshot page) => new(page.Id, page.Title, page.Markdown, page.Embeds);
}

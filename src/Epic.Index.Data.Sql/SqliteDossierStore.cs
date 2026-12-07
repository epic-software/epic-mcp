using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using Epic.Index;
using Epic.Index.Data.Sql.Rows;
using Epic.Index.Data.Sql.Stores;
using Epic.Index.Domain;
using Epic.Workspace.Contracts;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Storage;

namespace Epic.Index.Data.Sql;

/// <summary>
/// Persists complete dossier compositions as immutable revisions and reads them back through their pins.
/// </summary>
/// <param name="factory">Creates a context for each operation.</param>
/// <param name="catalog">Resolves the workspaces this host may serve.</param>
internal sealed class SqliteDossierStore(IDbContextFactory<IndexDbContext> factory, IWorkspaceCatalogQueryService catalog) : IDossierStore
{
    private const string DefaultSourceFolder = "Dossier sources";
    private const string UnavailableRevision = "This dossier revision is unavailable in the selected index.";

    /// <inheritdoc/>
    public async Task<IReadOnlyList<DossierEntry>> ListDossiersAsync(Guid workspaceId, string shortKey, CancellationToken cancellationToken)
    {
        try
        {
            await using IndexDbContext db = await factory.CreateDbContextAsync(cancellationToken).ConfigureAwait(false);
            return await new DossierRevisionStore(db, new DocumentStore(db))
                .ListHeadsAsync(catalog.RequireWorkspace(workspaceId, cancellationToken), shortKey, cancellationToken).ConfigureAwait(false);
        }
        catch (Exception error) when (IndexStorageFailures.Translate(error) is { } translated)
        {
            throw translated;
        }
    }

    /// <inheritdoc/>
    /// <remarks>
    /// Requires a domain-admitted composition and its normalized request hash. Checks retained upload passages with an
    /// ordinal substring match, keeps statement revisions immutable and compares the expected head, all under one
    /// writer lock. An identical replay returns before anything is staged, so no revision time is rewritten.
    /// </remarks>
    public DossierEntry SaveDossier(Guid workspaceId, string shortKey, DossierRevision revision, string requestHash,
        CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        try
        {
            using IndexDbContext db = factory.CreateDbContext();
            using IDbContextTransaction transaction = db.Database.BeginTransaction();
            Guid workspace = catalog.RequireWorkspace(workspaceId, cancellationToken);
            Dossier subject = revision.Dossier;
            var documents = new DocumentStore(db);
            var revisions = new DossierRevisionStore(db, documents);
            if (revisions.FindReplay(workspace, shortKey, subject.Id, revision.RevisionId, requestHash,
                    static () => new IndexConflictException("This dossier revision ID was already used for a different draft.")) is { } replay)
            {
                cancellationToken.ThrowIfCancellationRequested();
                transaction.Commit();
                return replay;
            }

            SavedDossier? head = revisions.Find(workspace, shortKey, subject.Id, null);
            if (head?.Entry.RevisionId != revision.ExpectedRevisionId)
            {
                throw new IndexConflictException("The dossier changed. Reload its current revision before saving.");
            }

            Guid dossierRowId;
            if (head is null)
            {
                if (!new IndexStore(db).Exists(workspace, shortKey) || revisions.IsDossierUsed(workspace, subject.Id))
                {
                    throw new ArgumentException("Choose an index and an unused dossier identity.");
                }

                dossierRowId = revisions.AddDossier(subject.Id, workspace, shortKey);
            }
            else
            {
                dossierRowId = head.Revision.DossierRowId;
            }

            foreach (IGrouping<DocumentId, SourceReference> cited in CitationsByDocument(revision.Statements))
            {
                cancellationToken.ThrowIfCancellationRequested();
                var markdown = Encoding.UTF8.GetString(documents.Read(workspace, shortKey, cited.Key.Value));
                if (cited.Any(citation => !markdown.Contains(citation.ExactPassage, StringComparison.Ordinal)))
                {
                    throw new ArgumentException("A cited passage does not match its uploaded source.");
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
            if (!documents.ContainsAll(workspace, shortKey, sourceIds))
            {
                throw new ArgumentException("Choose source documents from this index.");
            }

            revisions.AddSources(revisionRowId, workspace, shortKey, sourceIds);
            cancellationToken.ThrowIfCancellationRequested();
            db.SaveChanges();
            transaction.Commit();
            return new DossierEntry(subject.Id, revision.RevisionId, subject.Title, subject.Description);
        }
        catch (Exception error) when (IndexStorageFailures.Translate(error) is { } translated)
        {
            throw translated;
        }
    }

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
    public async Task<DossierActivitySnapshot[]> ReadDossierActivityAsync(Guid workspaceId, string shortKey, Guid dossierId,
        int? beforeSequence, int limit, CancellationToken cancellationToken)
    {
        try
        {
            await using IndexDbContext db = await factory.CreateDbContextAsync(cancellationToken).ConfigureAwait(false);
            await using SqliteTransaction transaction = await db.BeginDeferredTransactionAsync(cancellationToken).ConfigureAwait(false);
            await using IDbContextTransaction? enlistment = await db.Database.UseTransactionAsync(transaction, cancellationToken).ConfigureAwait(false);
            Guid workspace = catalog.RequireWorkspace(workspaceId, cancellationToken);
            var revisions = new DossierRevisionStore(db, new DocumentStore(db));
            SavedDossier head = await revisions.FindAsync(workspace, shortKey, dossierId, null, cancellationToken).ConfigureAwait(false)
                ?? throw new ArgumentException(UnavailableRevision);
            DossierActivitySnapshot[] activity = await revisions.HistoryAsync(workspace, shortKey, head.Revision, beforeSequence, limit,
                cancellationToken).ConfigureAwait(false);
            await transaction.CommitAsync(cancellationToken).ConfigureAwait(false);
            return activity;
        }
        catch (Exception error) when (IndexStorageFailures.Translate(error) is { } translated)
        {
            throw translated;
        }
    }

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
    public DossierEntry UploadDossierSource(Guid workspaceId, string shortKey, Guid dossierId, Guid uploadRevisionId,
        Guid? folderId, MarkdownDocument document, byte[] bytes, string? executiveSummary,
        CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        try
        {
            using IndexDbContext db = factory.CreateDbContext();
            using IDbContextTransaction transaction = db.Database.BeginTransaction();
            Guid workspace = catalog.RequireWorkspace(workspaceId, cancellationToken);
            var digest = Convert.ToHexString(SHA256.HashData(bytes));
            var requestHash = UploadRequestHash(folderId, document, digest, executiveSummary);
            var documents = new DocumentStore(db);
            var revisions = new DossierRevisionStore(db, documents);
            if (revisions.FindReplay(workspace, shortKey, dossierId, uploadRevisionId, requestHash,
                    static () => new UploadConflictException("This dossier revision ID was already used for a different request.")) is { } replay)
            {
                cancellationToken.ThrowIfCancellationRequested();
                transaction.Commit();
                return replay;
            }

            SavedDossier head = revisions.Find(workspace, shortKey, dossierId, null)
                ?? throw new UploadConflictException("This dossier is unavailable in the selected index.");
            DossierRevisionRow previous = head.Revision;
            var summary = previous.ExecutiveSummary;
            if (string.IsNullOrWhiteSpace(summary))
            {
                summary = executiveSummary ?? throw new UploadConflictException("Add an executive summary to upload dossier sources.");
            }
            else if (executiveSummary is not null && summary != executiveSummary)
            {
                throw new UploadConflictException("The dossier already has a different executive summary. Reopen it before uploading.");
            }

            Guid destination = folderId ?? new FolderStore(db).FindOrAdd(workspace, shortKey, DefaultSourceFolder);
            if (!documents.TryAdd(workspace, shortKey, destination, document, bytes, digest))
            {
                throw new UploadConflictException("Epic could not reserve a document ID. Retry the upload.");
            }

            // The new revision repeats every pin of its predecessor and attaches the upload.
            Guid revisionRowId = revisions.AddSuccessor(previous, uploadRevisionId, summary, requestHash, DateTimeOffset.UtcNow);
            revisions.AddSources(revisionRowId, workspace, shortKey, [document.Id.Value]);
            cancellationToken.ThrowIfCancellationRequested();
            db.SaveChanges();
            transaction.Commit();
            return head.Entry with { RevisionId = uploadRevisionId };
        }
        catch (Exception error) when (IndexStorageFailures.Translate(error) is { } translated)
        {
            throw translated;
        }
    }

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

    private async Task<T> ReadSavedAsync<T>(Guid workspaceId, string shortKey, Guid dossierId, Guid? revisionId, Func<SavedDossier, Task<T>> read,
        CancellationToken cancellationToken)
    {
        try
        {
            await using IndexDbContext db = await factory.CreateDbContextAsync(cancellationToken).ConfigureAwait(false);
            await using SqliteTransaction transaction = await db.BeginDeferredTransactionAsync(cancellationToken).ConfigureAwait(false);
            await using IDbContextTransaction? enlistment = await db.Database.UseTransactionAsync(transaction, cancellationToken).ConfigureAwait(false);
            var revisions = new DossierRevisionStore(db, new DocumentStore(db));
            SavedDossier saved = await revisions.FindAsync(catalog.RequireWorkspace(workspaceId, cancellationToken), shortKey, dossierId, revisionId,
                    cancellationToken).ConfigureAwait(false)
                ?? throw new ArgumentException(UnavailableRevision);
            T result = await read(saved).ConfigureAwait(false);
            await transaction.CommitAsync(cancellationToken).ConfigureAwait(false);
            return result;
        }
        catch (Exception error) when (IndexStorageFailures.Translate(error) is { } translated)
        {
            throw translated;
        }
    }

    // The citations of uploaded documents, one group per cited document.
    private static IEnumerable<IGrouping<DocumentId, SourceReference>> CitationsByDocument(IEnumerable<StatementRevision> statements) =>
        statements.SelectMany(statement => statement.SourceReferences)
            .Where(source => source.DocumentId is not null)
            .GroupBy(source => source.DocumentId!);

    // The field order and names are part of retained request hashes; changing them breaks replay of earlier uploads.
    private static string UploadRequestHash(Guid? folderId, MarkdownDocument document, string digest, string? executiveSummary)
    {
        var request = JsonSerializer.SerializeToUtf8Bytes(new { folderId, document.OriginalFileName, document.Title, digest },
            JsonSerializerOptions.Web);
        var requestHash = "upload/" + Convert.ToHexString(SHA256.HashData(request));
        return executiveSummary is null
            ? requestHash
            : requestHash + "/" + Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(executiveSummary)));
    }

    private static DossierPageDraft Draft(DossierPageSnapshot page) => new(page.Id, page.Title, page.Markdown, page.Embeds);
}

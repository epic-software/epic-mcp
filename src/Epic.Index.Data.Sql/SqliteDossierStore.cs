using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using Epic.Index;
using Epic.Index.Data.Sql.Rows;
using Epic.Index.Data.Sql.Stores;
using Epic.Index.Domain;
using Epic.Workspace.Contracts;

namespace Epic.Index.Data.Sql;

/// <summary>
/// Persists complete dossier compositions as immutable revisions and reads them back through their pins.
/// </summary>
/// <param name="database">Runs each operation in its own transaction.</param>
/// <param name="catalog">Resolves the workspaces this host may serve.</param>
internal sealed class SqliteDossierStore(IndexUnitOfWork database, IWorkspaceCatalogQueryService catalog) : IDossierStore
{
    private const string DefaultSourceFolder = "Dossier sources";
    private const string UnavailableRevision = "This dossier revision is unavailable in the selected index.";

    /// <inheritdoc/>
    public IReadOnlyList<DossierEntry> ListDossiers(Guid workspaceId, string shortKey) =>
        database.Read(session => session.DossierRevisions.ListHeads(catalog.RequireWorkspace(workspaceId), shortKey));

    /// <inheritdoc/>
    /// <remarks>
    /// Requires a domain-admitted composition and its normalized request hash. Checks retained upload passages with an
    /// ordinal substring match, keeps statement revisions immutable and compares the expected head, all under one
    /// writer lock. An identical replay returns before anything is staged, so no revision time is rewritten.
    /// </remarks>
    public DossierEntry SaveDossier(Guid workspaceId, string shortKey, DossierRevision revision, string requestHash,
        CancellationToken cancellationToken)
    {
        return database.Write(session =>
        {
            Guid workspace = catalog.RequireWorkspace(workspaceId);
            Dossier subject = revision.Dossier;
            if (session.DossierRevisions.FindReplay(workspace, shortKey, subject.Id, revision.RevisionId, requestHash,
                    "This dossier revision ID was already used for a different draft.") is { } replay)
            {
                return replay;
            }

            SavedDossier? head = session.DossierRevisions.Find(workspace, shortKey, subject.Id, null);
            if (head?.Entry.RevisionId != revision.ExpectedRevisionId)
            {
                throw new IndexConflictException("The dossier changed. Reload its current revision before saving.");
            }

            if (head is null)
            {
                if (!session.Indexes.Exists(workspace, shortKey) || session.DossierRevisions.IsDossierUsed(subject.Id))
                {
                    throw new ArgumentException("Choose an index and an unused dossier identity.");
                }

                session.DossierRevisions.AddDossier(subject.Id, workspace, shortKey);
            }

            foreach (IGrouping<DocumentId, SourceReference> cited in CitationsByDocument(revision.Statements))
            {
                cancellationToken.ThrowIfCancellationRequested();
                var markdown = Encoding.UTF8.GetString(session.Documents.Read(workspace, shortKey, cited.Key.Value));
                if (cited.Any(citation => !markdown.Contains(citation.ExactPassage, StringComparison.Ordinal)))
                {
                    throw new ArgumentException("A cited passage does not match its uploaded source.");
                }
            }

            session.Pins.Retain(subject.Id, revision.Statements, revision.CreatedAt);
            Guid mainPage = session.Pins.Pin(subject.Id, revision.MainPage, revision.CreatedAt);
            session.DossierRevisions.AddRevision(revision, mainPage, (head?.Revision.Sequence ?? 0) + 1, requestHash);
            for (var position = 0; position < revision.Subpages.Length; position++)
            {
                cancellationToken.ThrowIfCancellationRequested();
                DossierPageLink link = revision.Subpages[position];
                Guid page = session.Pins.Pin(subject.Id, link.Page, revision.CreatedAt);
                session.DossierRevisions.AddLink(link, revision.RevisionId, subject.Id, position, page);
            }

            string[] sourceIds = revision.SourceIds.Select(id => id.Value).ToArray();
            if (!session.Documents.ContainsAll(workspace, shortKey, sourceIds))
            {
                throw new ArgumentException("Choose source documents from this index.");
            }

            session.DossierRevisions.AddSources(revision.RevisionId, workspace, shortKey, sourceIds);
            return new DossierEntry(subject.Id, revision.RevisionId, subject.Title, subject.Description);
        }, cancellationToken);
    }

    /// <inheritdoc/>
    public DossierOutline ReadDossier(Guid workspaceId, string shortKey, Guid dossierId, Guid? revisionId) =>
        ReadSaved(workspaceId, shortKey, dossierId, revisionId, saved =>
        {
            DossierPageSnapshot main = saved.MainPage();
            return new DossierOutline(saved.Entry, saved.Revision.ExecutiveSummary, main, saved.Links(), saved.Sources(),
                saved.Statements([main]));
        });

    /// <inheritdoc/>
    public DossierActivitySnapshot[] ReadDossierActivity(Guid workspaceId, string shortKey, Guid dossierId,
        int? beforeSequence, int limit) => database.Read(session =>
        {
            Guid workspace = catalog.RequireWorkspace(workspaceId);
            SavedDossier head = session.DossierRevisions.Find(workspace, shortKey, dossierId, null)
                ?? throw new ArgumentException(UnavailableRevision);
            return session.DossierRevisions.History(workspace, shortKey, head.Revision, beforeSequence, limit);
        });

    /// <inheritdoc/>
    public (DossierPageSnapshot Page, DossierStatementDraft[] Statements) ReadDossierPage(Guid workspaceId, string shortKey,
        Guid dossierId, Guid revisionId, Guid pageId) => ReadSaved(workspaceId, shortKey, dossierId, revisionId, saved =>
        {
            DossierPageSnapshot page = saved.Page(pageId);
            return (page, saved.Statements([page]));
        });

    /// <inheritdoc/>
    public byte[] ReadDossierSource(Guid workspaceId, string shortKey, Guid dossierId, Guid revisionId, DocumentId documentId) =>
        ReadSaved(workspaceId, shortKey, dossierId, revisionId, saved => saved.Source(documentId));

    /// <inheritdoc/>
    /// <remarks>Callers must not mutate the request buffer during the operation.</remarks>
    public DossierEntry UploadDossierSource(Guid workspaceId, string shortKey, Guid dossierId, Guid uploadRevisionId,
        Guid? folderId, MarkdownDocument document, byte[] bytes, string? executiveSummary,
        CancellationToken cancellationToken)
    {
        return database.Write(session =>
        {
            Guid workspace = catalog.RequireWorkspace(workspaceId);
            var digest = Convert.ToHexString(SHA256.HashData(bytes));
            var requestHash = UploadRequestHash(folderId, document, digest, executiveSummary);
            if (session.DossierRevisions.FindReplay(workspace, shortKey, dossierId, uploadRevisionId, requestHash,
                    "This dossier revision ID was already used for a different request.") is { } replay)
            {
                return replay;
            }

            SavedDossier head = session.DossierRevisions.Find(workspace, shortKey, dossierId, null)
                ?? throw new ArgumentException("This dossier is unavailable in the selected index.");
            DossierRevisionRow previous = head.Revision;
            var summary = previous.ExecutiveSummary;
            if (string.IsNullOrWhiteSpace(summary))
            {
                summary = executiveSummary ?? throw new IndexConflictException("Add an executive summary to upload dossier sources.");
            }
            else if (executiveSummary is not null && summary != executiveSummary)
            {
                throw new IndexConflictException("The dossier already has a different executive summary. Reopen it before uploading.");
            }

            Guid destination = folderId ?? session.Folders.FindOrAdd(workspace, shortKey, DefaultSourceFolder);
            if (!session.Documents.TryAdd(workspace, shortKey, destination, document, bytes, digest))
            {
                throw new IndexConflictException("Epic could not reserve a document ID. Retry the upload.");
            }

            // The new revision repeats every pin of its predecessor and attaches the upload.
            session.DossierRevisions.AddSuccessor(previous, uploadRevisionId, summary, requestHash, DateTimeOffset.UtcNow);
            session.DossierRevisions.AddSources(uploadRevisionId, workspace, shortKey, [document.Id.Value]);
            return head.Entry with { RevisionId = uploadRevisionId };
        }, cancellationToken);
    }

    /// <inheritdoc/>
    public DossierDraft EditDossier(Guid workspaceId, string shortKey, Guid dossierId) =>
        ReadSaved(workspaceId, shortKey, dossierId, null, saved =>
        {
            DossierEntry entry = saved.Entry;
            DossierPageSnapshot main = saved.MainPage();
            (DossierPageSnapshot Page, string WhenToRead, Guid? ParentPageId)[] subpages = saved.Subpages();
            return new DossierDraft(dossierId, entry.RevisionId, entry.RevisionId, entry.Title, entry.Description,
                saved.Revision.ExecutiveSummary, Draft(main),
                subpages.Select(subpage => new DossierLinkDraft(Draft(subpage.Page), subpage.WhenToRead, subpage.ParentPageId)).ToArray(),
                saved.Sources().Select(source => source.Id).ToArray(),
                saved.Statements([main, .. subpages.Select(subpage => subpage.Page)]));
        });

    private T ReadSaved<T>(Guid workspaceId, string shortKey, Guid dossierId, Guid? revisionId, Func<SavedDossier, T> read) =>
        database.Read(session => read(session.DossierRevisions.Find(catalog.RequireWorkspace(workspaceId), shortKey, dossierId, revisionId)
            ?? throw new ArgumentException(UnavailableRevision)));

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

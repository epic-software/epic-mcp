using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using Epic.Index;
using Epic.Index.Data.Sql.RowMappers;
using Epic.Index.Data.Sql.Rows;
using Epic.Index.Data.Sql.StoredFormats;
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

    /// <inheritdoc/>
    public IReadOnlyList<DossierEntry> ListDossiers(Guid workspaceId, string shortKey) => database.Read(db =>
    {
        Guid workspace = catalog.RequireWorkspace(workspaceId);
        IQueryable<DossierRevisionRow> revisions = db.DossierRevisions;
        return (
            from dossier in db.Dossiers
            join head in revisions on dossier.DossierId equals head.DossierId
            where dossier.WorkspaceId == workspace && dossier.IndexKey == shortKey
                && head.Sequence == revisions.Where(revision => revision.DossierId == dossier.DossierId).Max(revision => revision.Sequence)
            orderby head.Title, dossier.DossierId
            select new DossierEntry(head.DossierId, head.RevisionId, head.Title, head.Description))
            .ToArray();
    });

    /// <inheritdoc/>
    /// <remarks>
    /// Requires a domain-admitted composition and its normalized request hash. Checks retained upload passages with an
    /// ordinal substring match, keeps statement revisions immutable and compares the expected head, all under one
    /// writer lock. An identical replay returns before anything is staged, so no revision time is rewritten.
    /// </remarks>
    public DossierEntry SaveDossier(Guid workspaceId, string shortKey, DossierRevision revision, string requestHash,
        CancellationToken cancellationToken) => database.Write(db =>
    {
        Guid workspace = catalog.RequireWorkspace(workspaceId);
        Dossier subject = revision.Dossier;
        if (Replay(db, workspace, shortKey, subject.Id, revision.RevisionId, requestHash,
                "This dossier revision ID was already used for a different draft.") is { } replay)
        {
            return replay;
        }

        var head = SavedDossier.Find(db, workspace, shortKey, subject.Id, null);
        if (head?.Entry.RevisionId != revision.ExpectedRevisionId)
        {
            throw new IndexConflictException("The dossier changed. Reload its current revision before saving.");
        }

        Guid dossier = subject.Id;
        Guid revisionId = revision.RevisionId;
        if (head is null)
        {
            if (!db.Indexes.Any(row => row.WorkspaceId == workspace && row.IndexKey == shortKey)
                || db.Dossiers.Any(row => row.DossierId == dossier))
            {
                throw new ArgumentException("Choose an index and an unused dossier identity.");
            }

            db.Add(new DossierRow { DossierId = dossier, WorkspaceId = workspace, IndexKey = shortKey });
        }

        VerifyCitedPassages(db, workspace, shortKey, revision.Statements, cancellationToken);
        var pins = new DossierPins(db, dossier, revision.CreatedAt);
        pins.Retain(revision.Statements);
        db.Add(new DossierRevisionRow
        {
            RevisionId = revisionId,
            DossierId = dossier,
            MainRecordingRevisionId = pins.Pin(revision.MainPage),
            Sequence = (head?.Revision.Sequence ?? 0) + 1,
            Title = subject.Title,
            Description = subject.Description,
            ExecutiveSummary = subject.ExecutiveSummary,
            RequestHash = requestHash,
            CreatedAtUtc = revision.CreatedAt
        });
        for (var position = 0; position < revision.Subpages.Length; position++)
        {
            cancellationToken.ThrowIfCancellationRequested();
            DossierPageLink link = revision.Subpages[position];
            db.Add(new DossierPageLinkRow
            {
                RevisionId = revisionId,
                Position = position,
                DossierId = dossier,
                RecordingRevisionId = pins.Pin(link.Page),
                WhenToRead = link.WhenToRead,
                ParentPageId = link.ParentPageId
            });
        }

        string[] sourceIds = revision.SourceIds.Select(id => id.Value).ToArray();
        if (sourceIds.Length != 0 && db.IndexDocuments.Count(row => row.WorkspaceId == workspace
                && row.IndexKey == shortKey && sourceIds.Contains(row.DocumentId)) != sourceIds.Length)
        {
            throw new ArgumentException("Choose source documents from this index.");
        }

        db.AddRange(sourceIds.Select(id => new DossierSourceRow
        {
            RevisionId = revisionId,
            WorkspaceId = workspace,
            IndexKey = shortKey,
            DocumentId = id
        }));
        return new DossierEntry(subject.Id, revision.RevisionId, subject.Title, subject.Description);
    }, cancellationToken);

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
        int? beforeSequence, int limit) =>
        ReadSaved(workspaceId, shortKey, dossierId, null, head => head.History(beforeSequence, limit));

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
        CancellationToken cancellationToken) => database.Write(db =>
    {
        Guid workspace = catalog.RequireWorkspace(workspaceId);
        var digest = Convert.ToHexString(SHA256.HashData(bytes));
        var requestHash = UploadRequestHash(folderId, document, digest, executiveSummary);
        if (Replay(db, workspace, shortKey, dossierId, uploadRevisionId, requestHash,
                "This dossier revision ID was already used for a different request.") is { } replay)
        {
            return replay;
        }

        SavedDossier head = SavedDossier.Find(db, workspace, shortKey, dossierId, null)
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

        Guid destination = folderId ?? SourceFolder(db, workspace, shortKey);
        if (!StoredMarkdown.TryAdd(db, workspace, shortKey, destination, document, bytes, digest))
        {
            throw new IndexConflictException("Epic could not reserve a document ID. Retry the upload.");
        }

        // The new revision repeats every pin of its predecessor and attaches the upload.
        db.Add(DossierRowMapper.ToSuccessor(previous, uploadRevisionId, summary, requestHash, DateTimeOffset.UtcNow));
        db.AddRange(db.DossierPageLinks.Where(link => link.RevisionId == previous.RevisionId).AsEnumerable()
            .Select(link => DossierRowMapper.ToCopy(link, uploadRevisionId)));
        db.AddRange(db.DossierSources.Where(source => source.RevisionId == previous.RevisionId).AsEnumerable()
            .Select(source => DossierRowMapper.ToCopy(source, uploadRevisionId))
            .Append(new DossierSourceRow
            {
                RevisionId = uploadRevisionId,
                WorkspaceId = workspace,
                IndexKey = shortKey,
                DocumentId = document.Id.Value
            }));
        return head.Entry with { RevisionId = uploadRevisionId };
    }, cancellationToken);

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
        database.Read(db => read(SavedDossier.Find(db, catalog.RequireWorkspace(workspaceId), shortKey, dossierId, revisionId)
            ?? throw new ArgumentException("This dossier revision is unavailable in the selected index.")));

    // A repeated revision ID returns its saved result only for the same request; any other use of the ID is a conflict.
    private static DossierEntry? Replay(IndexDbContext db, Guid workspace, string shortKey, Guid dossierId, Guid revisionId,
        string requestHash, string conflict)
    {
        var replay = SavedDossier.Find(db, workspace, shortKey, dossierId, revisionId);
        var reused = replay is null
            ? db.DossierRevisions.Any(row => row.RevisionId == revisionId)
            : replay.Revision.RequestHash != requestHash;
        return reused ? throw new IndexConflictException(conflict) : replay?.Entry;
    }

    private static void VerifyCitedPassages(IndexDbContext db, Guid workspace, string shortKey,
        IEnumerable<StatementRevision> statements, CancellationToken cancellationToken)
    {
        IEnumerable<SourceReference> citations = statements.SelectMany(statement => statement.SourceReferences)
            .Where(source => source.DocumentId is not null);
        foreach (IGrouping<DocumentId, SourceReference> document in citations.GroupBy(source => source.DocumentId!))
        {
            cancellationToken.ThrowIfCancellationRequested();
            var markdown = Encoding.UTF8.GetString(StoredMarkdown.Read(db, workspace, shortKey, document.Key.Value));
            if (document.Any(citation => !markdown.Contains(citation.ExactPassage, StringComparison.Ordinal)))
            {
                throw new ArgumentException("A cited passage does not match its uploaded source.");
            }
        }
    }

    private static Guid SourceFolder(IndexDbContext db, Guid workspace, string shortKey)
    {
        var nameKey = StoredNameKey.Write(DefaultSourceFolder);
        Guid? retained = db.IndexFolders
            .Where(row => row.WorkspaceId == workspace && row.IndexKey == shortKey && row.NameKey == nameKey)
            .Select(row => (Guid?)row.FolderId).SingleOrDefault();
        if (retained is { } existing)
        {
            return existing;
        }

        var folder = Guid.NewGuid();
        db.Add(new IndexFolderRow
        {
            FolderId = folder,
            WorkspaceId = workspace,
            IndexKey = shortKey,
            Name = DefaultSourceFolder,
            NameKey = nameKey
        });
        // Saved now, inside the same transaction, so the upload admission that follows finds its folder.
        db.SaveChanges();
        return folder;
    }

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

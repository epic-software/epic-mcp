using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using Epic.Labs.Index.Domain;
using Epic.Mcp;

namespace Epic.Labs.Index;

internal sealed partial class IndexDocuments
{
    internal IReadOnlyList<DossierEntry> ListDossiers(Guid workspaceId, string shortKey) => store.ListDossiers(workspaceId, shortKey);

    internal DossierEntry SaveDossier(Guid workspaceId, string shortKey, DossierDraft draft, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        _ = new KnowledgeIndex(workspaceId, shortKey, shortKey, "");
        ArgumentNullException.ThrowIfNull(draft);
        if (draft.RevisionId == Guid.Empty || draft.ExpectedRevisionId == Guid.Empty)
            throw new ArgumentException("Supply valid dossier revision identities.");

        var dossier = new Dossier(draft.DossierId, draft.Title?.Trim()!, draft.Description ?? "", draft.ExecutiveSummary);
        ArgumentNullException.ThrowIfNull(draft.SourceIds);
        ArgumentNullException.ThrowIfNull(draft.Subpages);
        var sourceIds = draft.SourceIds.Select(id => new DocumentId(id).Value).ToHashSet(StringComparer.Ordinal);
        if (sourceIds.Count != draft.SourceIds.Length) throw new ArgumentException("Attach each source only once.");

        var statementDrafts = draft.Statements ?? [];
        var statements = new Dictionary<Guid, StatementRevision>();
        var now = DateTimeOffset.UtcNow;
        foreach (var statement in statementDrafts)
        {
            if (statement is null || statement.Id == Guid.Empty || statement.RevisionId == Guid.Empty)
                throw new ArgumentException("Supply valid statement and revision identities.");
            var revision = new StatementRevision(dossier.Id, statement.Id, statement.Markdown, statement.Sources, now, statement.RevisionId);
            if (!statements.TryAdd(revision.RevisionId, revision))
                throw new ArgumentException("Supply each statement revision only once.");
            if (revision.SourceReferences.Any(source => source.DocumentId is { } id && !sourceIds.Contains(id)))
                throw new ArgumentException("Attach the uploaded documents cited by the dossier.");
        }

        var pageIds = new HashSet<Guid>();
        var referencedStatements = new HashSet<Guid>();
        var main = ValidatePage(draft.MainPage);
        var links = draft.Subpages.Select(link =>
        {
            ArgumentNullException.ThrowIfNull(link);
            return link with
            {
                Page = ValidatePage(link.Page),
                WhenToRead = link.WhenToRead?.Trim() ?? "",
                ParentPageId = link.ParentPageId == main.Id ? null : link.ParentPageId
            };
        }).ToArray();
        ValidatePageParents(links);
        if (referencedStatements.Count != statements.Count)
            throw new ArgumentException("Supply only statement revisions embedded by a page.");

        var normalized = draft with
        {
            Title = dossier.Title,
            Description = dossier.Description,
            ExecutiveSummary = dossier.ExecutiveSummary,
            MainPage = main,
            Subpages = links,
            SourceIds = sourceIds.Order(StringComparer.Ordinal).ToArray(),
            Statements = statementDrafts.OrderBy(statement => statement.RevisionId).ToArray()
        };
        var hash = Convert.ToHexString(SHA256.HashData(JsonSerializer.SerializeToUtf8Bytes(normalized, ModuleContract.Json)));
        return store.SaveDossier(workspaceId, shortKey, normalized, hash, now, cancellationToken);

        DossierPageDraft ValidatePage(DossierPageDraft page)
        {
            ArgumentNullException.ThrowIfNull(page);
            if (page.Id == Guid.Empty || !pageIds.Add(page.Id))
                throw new ArgumentException("Give the main page and each subpage distinct identities.");
            var embeds = page.Embeds ?? [];
            var pinned = embeds.Select(embed =>
            {
                if (embed is null || !statements.TryGetValue(embed.StatementRevisionId, out var statement))
                    throw new ArgumentException("Supply the exact statement revision for every embed.");
                referencedStatements.Add(embed.StatementRevisionId);
                return new StatementEmbed(statement, embed.Offset);
            });
            var revision = new RecordingRevision(dossier.Id, page.Title?.Trim()!, page.Markdown, now, pinned);
            return page with { Title = revision.Title, Embeds = embeds };
        }
    }

    private static void ValidatePageParents(DossierLinkDraft[] links)
    {
        var parents = links.ToDictionary(link => link.Page.Id, link => link.ParentPageId);
        var checkedPages = new HashSet<Guid>();
        foreach (var page in parents.Keys)
        {
            var ancestors = new HashSet<Guid>();
            for (Guid? current = page; current is { } id && !checkedPages.Contains(id);)
            {
                if (!parents.TryGetValue(id, out current))
                    throw new ArgumentException("Choose a parent from this dossier's subpages.");
                if (!ancestors.Add(id))
                    throw new ArgumentException("A page cannot be its own ancestor.");
            }
            checkedPages.UnionWith(ancestors);
        }
    }

    /// <summary>
    /// Admits original Markdown and attaches it without changing the authored pages.
    /// </summary>
    internal DossierEntry UploadDossierSource(Guid workspaceId, string shortKey, Guid dossierId, Guid uploadRevisionId,
        Guid? folderId, string fileName, string contentBase64, string? title, string? executiveSummary, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        _ = new KnowledgeIndex(workspaceId, shortKey, shortKey, "");
        if (dossierId == Guid.Empty || uploadRevisionId == Guid.Empty)
            throw new ArgumentException("Supply valid dossier and upload revision identities.");
        var bytes = DecodeUpload(contentBase64);
        var document = new MarkdownDocument(DocumentId.New(), fileName, bytes.Length, title, null);
        var summary = string.IsNullOrWhiteSpace(executiveSummary) ? null : executiveSummary.Trim();
        return store.UploadDossierSource(workspaceId, shortKey, dossierId, uploadRevisionId, folderId, document, bytes, summary, cancellationToken);
    }

    internal DossierRead ReadDossier(Guid workspaceId, string shortKey, Guid dossierId, Guid? revisionId)
    {
        var outline = store.ReadDossier(workspaceId, shortKey, dossierId, revisionId);
        return new(outline.Dossier, outline.ExecutiveSummary, RenderPage(outline.MainPage, outline.Statements), outline.Subpages, outline.Sources);
    }

    internal DossierPageRead ReadDossierPage(Guid workspaceId, string shortKey, Guid dossierId, Guid revisionId, Guid pageId)
    {
        var (page, statements) = store.ReadDossierPage(workspaceId, shortKey, dossierId, revisionId, pageId);
        return RenderPage(page, statements);
    }

    internal string ReadDossierSource(Guid workspaceId, string shortKey, Guid dossierId, Guid revisionId, string documentId) =>
        Decode(store.ReadDossierSource(workspaceId, shortKey, dossierId, revisionId, new DocumentId(documentId)));

    internal DossierDraft EditDossier(Guid workspaceId, string shortKey, Guid dossierId) =>
        store.EditDossier(workspaceId, shortKey, dossierId);

    private static DossierPageRead RenderPage(DossierPageSnapshot page, DossierStatementDraft[] statements)
    {
        var claims = statements.ToDictionary(statement => statement.RevisionId);
        var markdown = new StringBuilder();
        var cursor = 0;
        foreach (var embed in page.Embeds)
        {
            markdown.Append(page.Markdown, cursor, embed.Offset - cursor).Append(claims[embed.StatementRevisionId].Markdown);
            cursor = embed.Offset;
        }
        markdown.Append(page.Markdown, cursor, page.Markdown.Length - cursor);
        return new(page.Id, page.RevisionId, page.Title, markdown.ToString(), statements);
    }
}

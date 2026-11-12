using System.Text;
using Epic.Labs.Index.Contracts.Dossiers;
using Epic.Labs.Index.Domain;

namespace Epic.Labs.Index;

/// <summary>Applies Index admission and summary rules before handing data to storage.</summary>
internal sealed partial class IndexDocuments(IIndexStore store)
{
    private static readonly UTF8Encoding Utf8 = new(false, true);
    private const string SizeError = "Markdown uploads are limited to 10 MiB.";

    /// <summary>Lists the workspaces and their Index contents.</summary>
    internal IndexCatalog Catalog(string? projectKey) => store.Catalog(ResolveProjectKey(projectKey));

    /// <summary>
    /// Gives hosts a shared identity without requiring them to expose the same project model.
    /// </summary>
    internal static string? ResolveProjectKey(string? projectKey)
    {
        projectKey ??= Environment.GetEnvironmentVariable("EPIC_PROJECT_KEY");
        if (projectKey is null) return null;
        var key = projectKey.Trim();
        if (key.Length is 0 or > 512 || key.Any(char.IsControl))
            throw new ArgumentException("Choose a project key of 1 to 512 characters without control characters.");
        return key;
    }

    /// <summary>
    /// Requires an explicit project context before storing its preferred workspace.
    /// </summary>
    internal void LinkProjectWorkspace(string projectKey, Guid workspaceId) =>
        store.LinkProjectWorkspace(ResolveProjectKey(projectKey) ?? throw new ArgumentException("Choose a project key."), workspaceId);

    /// <summary>Admits the index metadata before storing it.</summary>
    internal IndexEntry CreateIndex(Guid workspaceId, string shortKey, string title, string description, CancellationToken cancellationToken)
    {
        var index = new KnowledgeIndex(workspaceId, shortKey, title, description);
        store.CreateIndex(index, cancellationToken);
        return new(workspaceId, index.ShortKey, index.Title, index.Description);
    }

    /// <summary>Validates the index and folder names before storing the folder.</summary>
    internal IndexFolder CreateFolder(Guid workspaceId, string shortKey, string name)
    {
        var index = new KnowledgeIndex(workspaceId, shortKey, shortKey, "");
        var folder = index.CreateFolder(name);
        store.CreateFolder(workspaceId, index.ShortKey, folder);
        return new(folder.Id, workspaceId, index.ShortKey, folder.Name);
    }

    /// <summary>Admits an upload without changing its original bytes.</summary>
    internal IndexDocument Upload(Guid workspaceId, string shortKey, Guid folderId, string fileName, string contentBase64,
        string? title, string? description, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        var bytes = DecodeUpload(contentBase64);
        return Save(workspaceId, shortKey, folderId, fileName, bytes, title, description, cancellationToken);
    }

    private static byte[] DecodeUpload(string contentBase64)
    {
        ArgumentNullException.ThrowIfNull(contentBase64);
        if (contentBase64.Length > (MarkdownDocument.MaximumSize + 2) / 3 * 4)
            throw new ArgumentException(SizeError);

        var bytes = Convert.FromBase64String(contentBase64);
        if (bytes.Length > MarkdownDocument.MaximumSize)
            throw new ArgumentException(SizeError);

        try { Utf8.GetCharCount(bytes); }
        catch (DecoderFallbackException) { throw new ArgumentException("The Markdown file must contain valid UTF-8."); }
        return bytes;
    }

    /// <summary>Validates the dossier contract and admits the normalized report in one save.</summary>
    internal IndexDocument SaveDossier(Guid workspaceId, string shortKey, Guid folderId, string fileName, string markdown,
        string? description, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        ArgumentException.ThrowIfNullOrWhiteSpace(markdown);
        var text = markdown.ReplaceLineEndings("\r\n");
        if (Utf8.GetByteCount(text) > MarkdownDocument.MaximumSize)
            throw new ArgumentException("Markdown documents are limited to 10 MiB.", nameof(markdown));

        var title = WorkItemDossierSchema.ReadTitle(text);
        return Save(workspaceId, shortKey, folderId, fileName, Utf8.GetBytes(text), title, description, cancellationToken);
    }

    /// <summary>Decodes the original upload for display.</summary>
    internal string ReadMarkdown(Guid workspaceId, string shortKey, string documentId) =>
        Decode(store.ReadDocument(workspaceId, shortKey, new DocumentId(documentId)));

    /// <summary>Decodes the exact source attached to a reservation.</summary>
    internal string ReadSummary(Guid requestId) => Decode(store.ReadSummarySource(requestId));

    /// <summary>Reserves a summary only after the source can be read.</summary>
    internal IndexSummaryReservation RequestSummary(Guid workspaceId, string shortKey, string documentId, bool suggestTitle)
    {
        var id = new DocumentId(documentId);
        _ = Decode(store.ReadDocument(workspaceId, shortKey, id));
        var reservation = new IndexSummaryReservation(Guid.NewGuid(), suggestTitle);
        store.ReserveSummary(workspaceId, shortKey, id, reservation);
        return reservation;
    }

    /// <summary>Reads the durable status of a reservation.</summary>
    internal IndexSummaryStatus SummaryStatus(Guid requestId) => store.SummaryStatus(requestId);

    /// <summary>Validates the authored summary before asking storage to complete the reservation.</summary>
    internal IndexDocumentSummary SaveSummary(Guid requestId, string[] sentences, string? suggestedTitle)
    {
        if (sentences is null || sentences.Length is < 1 or > 3 || sentences.Any(string.IsNullOrWhiteSpace))
            throw new ArgumentException("Provide one to three summary sentences.", nameof(sentences));

        var description = string.Join(" ", sentences.Select(sentence => sentence.Trim()));
        if (description.Length > 700)
            throw new ArgumentException("The summary exceeds 700 characters.", nameof(sentences));
        suggestedTitle = suggestedTitle?.Trim();
        if (suggestedTitle?.Length > 150)
            throw new ArgumentException("The suggested title exceeds 150 characters.", nameof(suggestedTitle));

        return store.CompleteSummary(requestId, new(description, suggestedTitle));
    }

    private IndexDocument Save(Guid workspaceId, string shortKey, Guid folderId, string fileName, byte[] bytes,
        string? title, string? description, CancellationToken cancellationToken)
    {
        for (var attempt = 0; attempt < 8; attempt++)
        {
            cancellationToken.ThrowIfCancellationRequested();
            var document = new MarkdownDocument(DocumentId.New(), fileName, bytes.Length, title, description);
            if (store.TryUpload(workspaceId, shortKey, folderId, document, bytes, cancellationToken))
                return new(document.Id.Value, folderId, document.Title, document.Description, document.Size, document.OriginalFileName);
        }

        throw new InvalidOperationException("Epic could not reserve a document ID. Retry the upload.");
    }

    private static string Decode(byte[] bytes)
    {
        var markdown = Utf8.GetString(bytes);
        return markdown.StartsWith('\uFEFF') ? markdown[1..] : markdown;
    }
}

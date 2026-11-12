namespace Epic.Index.Domain;

/// <summary>
/// Owns the folder and dossier inventory for one workspace index.
/// </summary>
/// <remarks>
/// Mutations require external synchronization. Collection properties expose live views, not snapshots.
/// This aggregate validates metadata; the storage layer must validate and retain upload bytes.
/// </remarks>
public sealed class KnowledgeIndex
{
    private readonly Dictionary<Guid, Folder> folders = new();
    private readonly List<Guid> dossierIds = [];

    /// <summary>
    /// Scopes the index to the workspace that owns it.
    /// </summary>
    public Guid WorkspaceId { get; }

    /// <summary>
    /// Keeps index lookup independent of its display title within the workspace.
    /// </summary>
    public string ShortKey { get; }

    /// <summary>
    /// Identifies the index in workspace navigation.
    /// </summary>
    public string Title { get; }

    /// <summary>
    /// Describes the material the index collects.
    /// </summary>
    public string Description { get; }

    /// <summary>
    /// Keeps folder membership flat so every document has one owning folder.
    /// </summary>
    public IReadOnlyCollection<Folder> Folders => folders.Values;

    /// <summary>
    /// Tracks membership while each dossier retains its own aggregate boundary.
    /// </summary>
    public IReadOnlyList<Guid> DossierIds { get; }

    /// <summary>
    /// Establishes an index with a stable workspace-relative key.
    /// </summary>
    /// <param name="workspaceId">A nonempty workspace identity.</param>
    /// <param name="shortKey">One to 20 lowercase ASCII letters, digits or hyphens, excluding Windows device names.</param>
    /// <param name="title">A nonblank display title.</param>
    /// <param name="description">A non-null description; an empty value is allowed.</param>
    /// <exception cref="ArgumentNullException">A required string is null.</exception>
    /// <exception cref="ArgumentException">The workspace identity, key or title is invalid.</exception>
    public KnowledgeIndex(Guid workspaceId, string shortKey, string title, string description)
    {
        if (workspaceId == Guid.Empty)
            throw new ArgumentException("A workspace identity is required.", nameof(workspaceId));

        UploadName.Validate(shortKey, nameof(shortKey));
        if (shortKey.Length > 20 ||
            !shortKey.All(static character => character is >= 'a' and <= 'z' or >= '0' and <= '9' or '-'))
        {
            throw new ArgumentException("Use up to 20 lowercase ASCII letters, digits or hyphens.", nameof(shortKey));
        }

        ArgumentException.ThrowIfNullOrWhiteSpace(title);
        ArgumentNullException.ThrowIfNull(description);

        WorkspaceId = workspaceId;
        ShortKey = shortKey;
        Title = title;
        Description = description;
        DossierIds = dossierIds.AsReadOnly();
    }

    /// <summary>
    /// Prevents ambiguous folder selection by reserving each name within the index.
    /// </summary>
    /// <param name="name">A nonblank Windows-safe name without surrounding whitespace or a trailing period.</param>
    /// <returns>The new folder, already added to this index.</returns>
    /// <exception cref="ArgumentNullException"><paramref name="name"/> is null.</exception>
    /// <exception cref="ArgumentException">The name contains invalid characters or uses a reserved device name.</exception>
    /// <exception cref="InvalidOperationException">The name already exists, compared without case.</exception>
    public Folder CreateFolder(string name)
    {
        var folder = new Folder(name);
        if (folders.Values.Any(existing => StringComparer.OrdinalIgnoreCase.Equals(existing.Name, folder.Name)))
            throw new InvalidOperationException("The folder name is already in use in this index.");

        folders.Add(folder.Id, folder);
        return folder;
    }

    /// <summary>
    /// Creates a dossier and registers its identity with this index.
    /// </summary>
    /// <param name="title">A nonblank dossier title.</param>
    /// <param name="description">A non-null description; an empty value is allowed.</param>
    /// <param name="executiveSummary">A nonblank summary, trimmed before storage.</param>
    /// <returns>A separate dossier aggregate whose identity is registered in <see cref="DossierIds"/>.</returns>
    /// <exception cref="ArgumentNullException">The title or description is null.</exception>
    /// <exception cref="ArgumentException">The title or executive summary is blank or the summary is null.</exception>
    public Dossier CreateDossier(string title, string description, string executiveSummary)
    {
        var dossier = new Dossier(title, description, executiveSummary);
        dossierIds.Add(dossier.Id);
        return dossier;
    }

    /// <summary>
    /// Admits validated upload metadata only to a folder that belongs to this index.
    /// </summary>
    /// <param name="folderId">An existing folder in this index.</param>
    /// <param name="documentId">A non-null identity unique across all folders in this index.</param>
    /// <param name="originalFileName">A Windows-safe filename ending in <c>.md</c>, compared without case within the folder.</param>
    /// <param name="size">The content size in bytes, from zero through <see cref="MarkdownDocument.MaximumSize"/> inclusive.</param>
    /// <param name="title">A nonblank title, or null to use the filename without its extension.</param>
    /// <param name="description">A description, or null to store an empty string.</param>
    /// <returns>The metadata registered in the owning folder. No payload bytes are written.</returns>
    /// <exception cref="ArgumentNullException">The document identity or filename is null.</exception>
    /// <exception cref="ArgumentException">The folder is unknown, or a supplied name or title is invalid.</exception>
    /// <exception cref="ArgumentOutOfRangeException">The size is outside the allowed byte range.</exception>
    /// <exception cref="InvalidOperationException">The document identity or folder-local filename is already registered.</exception>
    public MarkdownDocument RegisterDocument(Guid folderId, DocumentId documentId, string originalFileName,
        long size, string? title = null, string? description = null)
    {
        if (!folders.TryGetValue(folderId, out var folder))
            throw new ArgumentException("The folder does not belong to this index.", nameof(folderId));

        var document = new MarkdownDocument(documentId, originalFileName, size, title, description);
        if (folders.Values.Any(existing => existing.Documents.Any(item => item.Id == document.Id)))
            throw new InvalidOperationException("The document ID is already in use in this index.");

        folder.AddDocument(document);
        return document;
    }
}

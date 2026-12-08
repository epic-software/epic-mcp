using Epic.Primitives;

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
    private readonly Dictionary<Guid, Folder> _folders = new();
    private readonly List<Guid> _dossierIds = [];
    private readonly HashSet<DocumentId> _documentIds = [];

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
    public IReadOnlyCollection<Folder> Folders => _folders.Values;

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
    /// <exception cref="InputRuleException">The workspace identity, key or title is invalid.</exception>
    public KnowledgeIndex(Guid workspaceId, string shortKey, string title, string description)
    {
        if (workspaceId == Guid.Empty)
        {
            throw new InputRuleException("A workspace identity is required.", nameof(workspaceId));
        }

        UploadName.Validate(shortKey, nameof(shortKey));
        if (shortKey.Length > 20 ||
            !shortKey.All(static character => character is >= 'a' and <= 'z' or >= '0' and <= '9' or '-'))
        {
            throw new InputRuleException("Use up to 20 lowercase ASCII letters, digits or hyphens.", nameof(shortKey));
        }

        InputRuleException.RequireText(title);
        ArgumentNullException.ThrowIfNull(description);

        WorkspaceId = workspaceId;
        ShortKey = shortKey;
        Title = title;
        Description = description;
        DossierIds = _dossierIds.AsReadOnly();
    }

    /// <summary>
    /// Restores a complete catalog inside its owner's transaction so admission sees retained state.
    /// </summary>
    /// <exception cref="ArgumentNullException">A required string, sequence or folder entry is null.</exception>
    /// <exception cref="InputRuleException">Metadata or retained identities and membership are invalid.</exception>
    public static KnowledgeIndex Restore(Guid workspaceId, string shortKey, string title, string description,
        IEnumerable<Folder> folders, IEnumerable<Guid> dossierIds)
    {
        ArgumentNullException.ThrowIfNull(folders);
        ArgumentNullException.ThrowIfNull(dossierIds);
        var index = new KnowledgeIndex(workspaceId, shortKey, title, description);
        foreach (Folder folder in folders)
        {
            ArgumentNullException.ThrowIfNull(folder);
            if (index._folders.ContainsKey(folder.Id) ||
                index._folders.Values.Any(existing => IndexNameKey.Write(existing.Name) == IndexNameKey.Write(folder.Name)))
            {
                throw new InputRuleException("Folder identities and names must be unique.", nameof(folders));
            }

            var owned = Folder.Restore(folder.Id, folder.Name, folder.Documents);
            foreach (MarkdownDocument document in owned.Documents)
            {
                if (!index._documentIds.Add(document.Id))
                {
                    throw new InputRuleException("Document identities must be unique within the index.", nameof(folders));
                }
            }

            index._folders.Add(owned.Id, owned);
        }

        foreach (Guid dossierId in dossierIds)
        {
            if (dossierId == Guid.Empty || index._dossierIds.Contains(dossierId))
            {
                throw new InputRuleException("Dossier identities must be nonempty and unique.", nameof(dossierIds));
            }

            index._dossierIds.Add(dossierId);
        }

        return index;
    }

    /// <summary>
    /// Prevents ambiguous folder selection by reserving each name within the index.
    /// </summary>
    /// <param name="name">A nonblank Windows-safe name without surrounding whitespace or a trailing period.</param>
    /// <returns>The new folder, already added to this index.</returns>
    /// <exception cref="ArgumentNullException"><paramref name="name"/> is null.</exception>
    /// <exception cref="InputRuleException">The name contains invalid characters or uses a reserved device name.</exception>
    /// <exception cref="IndexConflictException">The name already exists, compared without case.</exception>
    public Folder CreateFolder(string name)
    {
        var folder = new Folder(name);
        if (_folders.Values.Any(existing => IndexNameKey.Write(existing.Name) == IndexNameKey.Write(folder.Name)))
        {
            throw new IndexConflictException("The folder name is already in use in this index.");
        }

        _folders.Add(folder.Id, folder);
        return folder;
    }

    /// <summary>
    /// Creates a dossier and registers its identity with this index.
    /// </summary>
    /// <param name="title">A nonblank dossier title.</param>
    /// <param name="description">A non-null description; an empty value is allowed.</param>
    /// <param name="executiveSummary">A nonblank summary, trimmed before storage.</param>
    /// <returns>A separate dossier aggregate whose identity is registered in <see cref="DossierIds"/>.</returns>
    /// <exception cref="ArgumentNullException">The title, description or executive summary is null.</exception>
    /// <exception cref="InputRuleException">The title or executive summary is blank.</exception>
    public Dossier CreateDossier(string title, string description, string executiveSummary)
    {
        var dossier = new Dossier(title, description, executiveSummary);
        _dossierIds.Add(dossier.Id);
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
    /// <exception cref="InputRuleException">The folder is unknown, or a supplied name or title is invalid.</exception>
    /// <exception cref="ArgumentOutOfRangeException">The size is outside the allowed byte range.</exception>
    /// <exception cref="IndexConflictException">The document identity or folder-local filename is already registered.</exception>
    public MarkdownDocument RegisterDocument(Guid folderId, DocumentId documentId, string originalFileName,
        long size, string? title = null, string? description = null) =>
        TryRegisterDocument(folderId, documentId, originalFileName, size, title, description) ??
        throw new IndexConflictException("The document ID is already in use in this index.");

    /// <summary>
    /// Leaves membership unchanged on an identity collision so callers can retry a candidate.
    /// </summary>
    /// <returns>The registered metadata, or null when the identity already belongs to this index.</returns>
    /// <exception cref="ArgumentNullException">The document identity or filename is null.</exception>
    /// <exception cref="InputRuleException">The folder, filename or supplied title is invalid.</exception>
    /// <exception cref="ArgumentOutOfRangeException">The size is outside the permitted byte range.</exception>
    /// <exception cref="IndexConflictException">The folder-local filename already exists.</exception>
    public MarkdownDocument? TryRegisterDocument(Guid folderId, DocumentId documentId, string originalFileName,
        long size, string? title = null, string? description = null)
    {
        if (!_folders.TryGetValue(folderId, out Folder? folder))
        {
            throw new InputRuleException("Choose a folder in this index.", nameof(folderId));
        }

        var document = MarkdownDocument.Create(documentId, originalFileName, size, title, description);
        if (_documentIds.Contains(document.Id))
        {
            return null;
        }

        folder.AddDocument(document);
        _documentIds.Add(document.Id);
        return document;
    }
}

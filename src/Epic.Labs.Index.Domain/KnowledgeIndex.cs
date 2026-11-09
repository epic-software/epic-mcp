namespace Epic.Labs.Index.Domain;

/// <summary>
/// Owns the folder and dossier inventory for one workspace index.
/// </summary>
public sealed class KnowledgeIndex
{
    private readonly Dictionary<Guid, Folder> folders = new();
    private readonly List<Guid> dossierIds = [];

    /// <summary>
    /// Scopes the index to the workspace that owns it.
    /// </summary>
    public Guid WorkspaceId { get; }

    /// <summary>
    /// Addresses the index within the workspace and anchors its upload directory.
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
    /// Keeps folder membership flat so every document has a single directory.
    /// </summary>
    public IReadOnlyCollection<Folder> Folders => folders.Values;

    /// <summary>
    /// Tracks membership while each dossier retains its own aggregate boundary.
    /// </summary>
    public IReadOnlyList<Guid> DossierIds { get; }

    /// <summary>
    /// Establishes an index with a stable workspace-relative key.
    /// </summary>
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
    /// Adds a directory whose name cannot collide with another folder in the index.
    /// </summary>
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
    public Dossier CreateDossier(string title, string description, string executiveSummary)
    {
        var dossier = new Dossier(title, description, executiveSummary);
        dossierIds.Add(dossier.Id);
        return dossier;
    }

    /// <summary>
    /// Admits validated upload metadata only to a folder that belongs to this index.
    /// </summary>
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

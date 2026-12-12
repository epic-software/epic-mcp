namespace Epic.Index.Domain;

/// <summary>
/// Groups documents at a single level of the index.
/// </summary>
public sealed class Folder
{
    private readonly Dictionary<string, MarkdownDocument> _documents = new(StringComparer.Ordinal);

    /// <summary>
    /// Keeps folder identity independent of its display name.
    /// </summary>
    public Guid Id { get; }

    /// <summary>
    /// The longest name a new folder may have, in characters. A list of sources is one answer, so what one entry adds
    /// to it has a bound.
    /// </summary>
    public const int MaximumNameLength = 255;

    /// <summary>
    /// Gives documents a readable grouping in the index catalog.
    /// </summary>
    public string Name { get; }

    /// <summary>
    /// Lists documents whose membership is managed by the index.
    /// </summary>
    /// <remarks>This is a live view. Do not enumerate it concurrently with index mutations.</remarks>
    public IReadOnlyCollection<MarkdownDocument> Documents => _documents.Values;

    /// <summary>
    /// Keeps folder labels subject to the same naming rules as uploads.
    /// </summary>
    /// <exception cref="IndexRuleException">The name breaks a naming rule or is longer than <see cref="MaximumNameLength"/>.</exception>
    internal Folder(string name) : this(Guid.NewGuid(), name)
    {
        // Only a new folder is bounded. A folder that was stored before the bound existed is still restored.
        if (name.Length > MaximumNameLength)
        {
            throw new IndexRuleException($"Use a folder name of up to {MaximumNameLength} characters.", nameof(name));
        }
    }

    private Folder(Guid id, string name)
    {
        if (id == Guid.Empty)
        {
            throw new IndexRuleException("A folder ID is required.", nameof(id));
        }

        Id = id;
        UploadName.Validate(name, nameof(name));
        Name = name;
    }

    /// <summary>
    /// Restores retained identity and membership without generating replacement IDs.
    /// </summary>
    /// <exception cref="ArgumentNullException">The document sequence or a document entry is null.</exception>
    /// <exception cref="IndexRuleException">The identity or name is invalid.</exception>
    /// <exception cref="IndexConflictException">A filename occurs more than once.</exception>
    public static Folder Restore(Guid id, string name, IEnumerable<MarkdownDocument> documents)
    {
        ArgumentNullException.ThrowIfNull(documents);
        var folder = new Folder(id, name);
        foreach (MarkdownDocument document in documents)
        {
            ArgumentNullException.ThrowIfNull(document);
            folder.AddDocument(document);
        }

        return folder;
    }

    /// <summary>
    /// Enforces the upload name conflict rule within this folder.
    /// </summary>
    internal void AddDocument(MarkdownDocument document)
    {
        if (!_documents.TryAdd(IndexNameKey.Write(document.OriginalFileName), document))
        {
            throw new IndexConflictException("A document with that filename already exists in this folder.");
        }
    }
}

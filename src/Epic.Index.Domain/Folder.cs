using Epic.Primitives;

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
    internal Folder(string name) : this(Guid.NewGuid(), name)
    {
    }

    private Folder(Guid id, string name)
    {
        if (id == Guid.Empty)
        {
            throw new InputRuleException("A folder ID is required.", nameof(id));
        }

        Id = id;
        UploadName.Validate(name, nameof(name));
        Name = name;
    }

    /// <summary>
    /// Restores retained identity and membership without generating replacement IDs.
    /// </summary>
    /// <exception cref="ArgumentNullException">The name, document sequence or a document entry is null.</exception>
    /// <exception cref="InputRuleException">The identity or name is invalid.</exception>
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

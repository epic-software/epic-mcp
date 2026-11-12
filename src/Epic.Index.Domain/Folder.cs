namespace Epic.Index.Domain;

/// <summary>
/// Groups documents at a single level of the index.
/// </summary>
public sealed class Folder
{
    private readonly Dictionary<string, MarkdownDocument> documents = new(StringComparer.OrdinalIgnoreCase);

    /// <summary>
    /// Keeps folder identity independent of its display name.
    /// </summary>
    public Guid Id { get; } = Guid.NewGuid();

    /// <summary>
    /// Gives documents a readable grouping in the index catalog.
    /// </summary>
    public string Name { get; }

    /// <summary>
    /// Lists documents whose membership is managed by the index.
    /// </summary>
    /// <remarks>This is a live view. Do not enumerate it concurrently with index mutations.</remarks>
    public IReadOnlyCollection<MarkdownDocument> Documents => documents.Values;

    /// <summary>
    /// Keeps folder labels subject to the same naming rules as uploads.
    /// </summary>
    internal Folder(string name)
    {
        UploadName.Validate(name, nameof(name));
        Name = name;
    }

    /// <summary>
    /// Enforces the upload name conflict rule within this folder.
    /// </summary>
    internal void AddDocument(MarkdownDocument document)
    {
        if (!documents.TryAdd(document.OriginalFileName, document))
            throw new InvalidOperationException("This folder already contains a document with that filename.");
    }
}

namespace Epic.Labs.Index.Domain;

/// <summary>
/// Groups documents at a single level of the index.
/// </summary>
public sealed class Folder
{
    private readonly Dictionary<string, MarkdownDocument> documents = new(StringComparer.OrdinalIgnoreCase);

    /// <summary>
    /// Addresses a folder independently of its storage name.
    /// </summary>
    public Guid Id { get; } = Guid.NewGuid();

    /// <summary>
    /// Supplies a stable label and directory segment for the folder.
    /// </summary>
    public string Name { get; }

    /// <summary>
    /// Lists documents whose membership is managed by the index.
    /// </summary>
    public IReadOnlyCollection<MarkdownDocument> Documents => documents.Values;

    /// <summary>
    /// Reserves a safe name for one directory level.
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

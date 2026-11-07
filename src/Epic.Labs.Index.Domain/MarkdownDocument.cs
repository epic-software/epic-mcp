namespace Epic.Labs.Index.Domain;

/// <summary>
/// Describes the validated Markdown stored under a folder.
/// </summary>
public sealed class MarkdownDocument
{
    /// <summary>
    /// Bounds the bytes a prototype upload can retain.
    /// </summary>
    public const long MaximumSize = 10 * 1024 * 1024;

    /// <summary>
    /// Keeps the storage identity stable independently of the display metadata.
    /// </summary>
    public DocumentId Id { get; }

    /// <summary>
    /// Supplies a readable label in the folder listing.
    /// </summary>
    public string Title { get; }

    /// <summary>
    /// Gives the user context before opening the document.
    /// </summary>
    public string Description { get; }

    /// <summary>
    /// Records the byte count measured from the uploaded content.
    /// </summary>
    public long Size { get; }

    /// <summary>
    /// Preserves the source name for display and download.
    /// </summary>
    public string OriginalFileName { get; }

    /// <summary>
    /// Records upload metadata after the caller has validated the bytes.
    /// </summary>
    internal MarkdownDocument(DocumentId id, string originalFileName, long size, string? title, string? description)
    {
        ArgumentNullException.ThrowIfNull(id);
        UploadName.Validate(originalFileName, nameof(originalFileName));
        if (originalFileName.Length <= 3 || !originalFileName.EndsWith(".md", StringComparison.OrdinalIgnoreCase))
            throw new ArgumentException("Use a filename ending in .md.", nameof(originalFileName));

        ArgumentOutOfRangeException.ThrowIfNegative(size);
        ArgumentOutOfRangeException.ThrowIfGreaterThan(size, MaximumSize);
        title ??= originalFileName[..^3];
        ArgumentException.ThrowIfNullOrWhiteSpace(title);

        Id = id;
        OriginalFileName = originalFileName;
        Size = size;
        Title = title;
        Description = description ?? string.Empty;
    }
}

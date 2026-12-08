using Epic.Primitives;

namespace Epic.Index.Domain;

/// <summary>
/// Describes the validated Markdown stored under a folder.
/// </summary>
public sealed class MarkdownDocument
{
    /// <summary>
    /// Limits each upload to 10 MiB, or 10,485,760 bytes, inclusive.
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
    /// Admits upload metadata before bytes enter an index transaction.
    /// </summary>
    /// <exception cref="ArgumentNullException">The identity or filename is null.</exception>
    /// <exception cref="InputRuleException">The filename or supplied title is invalid.</exception>
    /// <exception cref="ArgumentOutOfRangeException">The size is outside the permitted byte range.</exception>
    public static MarkdownDocument Create(DocumentId id, string originalFileName, long size,
        string? title = null, string? description = null) => new(id, originalFileName, size, title, description);

    /// <summary>
    /// Records upload metadata after the caller has validated the bytes.
    /// </summary>
    /// <remarks>
    /// This constructor checks the name and declared size only. It does not inspect content, verify UTF-8
    /// or compare the declared size with a payload. A null title uses the filename stem; a null description becomes empty.
    /// </remarks>
    private MarkdownDocument(DocumentId id, string originalFileName, long size, string? title, string? description)
    {
        ArgumentNullException.ThrowIfNull(id);
        UploadName.Validate(originalFileName, nameof(originalFileName));
        if (originalFileName.Length <= 3 || !originalFileName.EndsWith(".md", StringComparison.OrdinalIgnoreCase))
        {
            throw new InputRuleException("Use a filename ending in .md.", nameof(originalFileName));
        }

        ArgumentOutOfRangeException.ThrowIfNegative(size);
        ArgumentOutOfRangeException.ThrowIfGreaterThan(size, MaximumSize);
        title ??= originalFileName[..^3];
        InputRuleException.RequireText(title);

        Id = id;
        OriginalFileName = originalFileName;
        Size = size;
        Title = title;
        Description = description ?? string.Empty;
    }
}

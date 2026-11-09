namespace Epic.Labs.Index.Domain;

/// <summary>
/// Preserves the evidence behind a statement even if the source later changes.
/// </summary>
public sealed record SourceReference
{
    /// <summary>
    /// Identifies the cited document by its published title.
    /// </summary>
    public string Title { get; }

    /// <summary>
    /// Names the publication or site when known.
    /// </summary>
    public string? Publication { get; }

    /// <summary>
    /// Preserves the publication date when the source provides one.
    /// </summary>
    public DateOnly? PublishedOn { get; }

    /// <summary>
    /// Keeps a URL, file location, or other document locator for finding the source again.
    /// </summary>
    public string Locator { get; }

    /// <summary>
    /// Links evidence to a retained upload when it comes from the Index library.
    /// </summary>
    public string? DocumentId { get; }

    /// <summary>
    /// Keeps an optional page or section for finding the passage within the document.
    /// </summary>
    public string? PassageLocation { get; }

    /// <summary>
    /// Preserves the selected passage as captured, including whitespace.
    /// </summary>
    public string ExactPassage { get; }

    /// <summary>
    /// Records when the passage was retrieved.
    /// </summary>
    public DateTimeOffset RetrievedAt { get; }

    /// <summary>
    /// Captures a passage and the facts needed to cite it.
    /// </summary>
    public SourceReference(string title, string locator, string exactPassage, DateTimeOffset retrievedAt,
        string? publication = null, DateOnly? publishedOn = null, string? passageLocation = null, string? documentId = null)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(title);
        ArgumentException.ThrowIfNullOrWhiteSpace(locator);
        ArgumentException.ThrowIfNullOrWhiteSpace(exactPassage);
        Title = title;
        Publication = publication;
        PublishedOn = publishedOn;
        Locator = locator;
        DocumentId = documentId is null ? null : new DocumentId(documentId).Value;
        PassageLocation = passageLocation;
        ExactPassage = exactPassage;
        RetrievedAt = retrievedAt;
    }
}

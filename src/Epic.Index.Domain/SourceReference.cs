namespace Epic.Index.Domain;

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
    /// <param name="title">A nonblank source title.</param>
    /// <param name="locator">A nonblank locator. URI syntax and reachability are not checked.</param>
    /// <param name="exactPassage">A nonblank passage, retained with its original whitespace.</param>
    /// <param name="retrievedAt">The caller-supplied retrieval time, including its UTC offset.</param>
    /// <param name="publication">The publication name, or null when unknown.</param>
    /// <param name="publishedOn">The publication date, or null when unknown.</param>
    /// <param name="passageLocation">A page or section locator, or null when unavailable.</param>
    /// <param name="documentId">A canonical <see cref="Domain.DocumentId"/> value, or null for an external source.</param>
    /// <exception cref="ArgumentNullException">A required string is null.</exception>
    /// <exception cref="ArgumentException">A required string is blank or the document identity is invalid.</exception>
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

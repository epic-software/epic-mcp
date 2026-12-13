using System.Text.Json.Serialization;
using Epic.Index.Domain;

namespace Epic.Index;

/// <summary>
/// Keeps citation wire fields separate from the validated domain identity.
/// </summary>
/// <remarks>
/// JSON without the time of retrieval is refused: read as its default, it would state a time that nobody gave.
/// </remarks>
/// <param name="Title">Title of the source.</param>
/// <param name="Locator">Where the source can be found, such as a URL or a document reference.</param>
/// <param name="ExactPassage">The passage that supports the statement, quoted exactly. For an uploaded document it must occur verbatim in that document.</param>
/// <param name="RetrievedAt">When the source was read, as an ISO 8601 date and time with offset.</param>
/// <param name="Publication">Publication or publisher of the source; null when unknown.</param>
/// <param name="PublishedOn">Publication date as YYYY-MM-DD; null when unknown.</param>
/// <param name="PassageLocation">Where in the source the passage is, such as a page or section; null when not given.</param>
/// <param name="DocumentId">Document ID of the uploaded Index document the passage comes from; null for an external source. The document must be in sourceIds.</param>
public sealed record SourceReferenceDraft(
    [property: JsonPropertyOrder(0)] string Title,
    [property: JsonPropertyOrder(3)] string Locator,
    [property: JsonPropertyOrder(6)] string ExactPassage,
    [property: JsonPropertyOrder(7), JsonRequired] DateTimeOffset RetrievedAt,
    [property: JsonPropertyOrder(1)] string? Publication = null,
    [property: JsonPropertyOrder(2)] DateOnly? PublishedOn = null,
    [property: JsonPropertyOrder(5)] string? PassageLocation = null,
    [property: JsonPropertyOrder(4)] string? DocumentId = null)
{
    /// <summary>
    /// Reports malformed upload identities using the input field rather than a nested constructor parameter.
    /// </summary>
    /// <exception cref="IndexRuleException">A required citation string is missing or blank, or the document input is invalid.</exception>
    public SourceReference ToDomain()
    {
        DocumentId? identity = null;
        if (DocumentId is not null)
        {
            try
            {
                identity = new DocumentId(DocumentId);
            }
            catch (IndexRuleException error)
            {
                throw new IndexRuleException("The document identity is invalid.", "documentId", error);
            }
        }

        return new SourceReference(Title, Locator, ExactPassage, RetrievedAt, Publication, PublishedOn, PassageLocation, identity);
    }

    /// <summary>
    /// Preserves the citation JSON shape without exposing domain serialization decisions.
    /// </summary>
    /// <exception cref="ArgumentNullException">The source is null.</exception>
    public static SourceReferenceDraft FromDomain(SourceReference source)
    {
        ArgumentNullException.ThrowIfNull(source);
        return new(source.Title, source.Locator, source.ExactPassage, source.RetrievedAt,
            source.Publication, source.PublishedOn, source.PassageLocation, source.DocumentId?.Value);
    }
}

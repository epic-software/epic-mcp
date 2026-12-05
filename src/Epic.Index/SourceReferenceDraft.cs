using System.ComponentModel;
using System.Text.Json.Serialization;
using Epic.Index.Domain;

namespace Epic.Index;

/// <summary>
/// Keeps citation wire fields separate from the validated domain identity.
/// </summary>
public sealed record SourceReferenceDraft(
    [property: JsonPropertyOrder(0)][property: Description("Title of the source.")] string Title,
    [property: JsonPropertyOrder(3)][property: Description("Where the source can be found, such as a URL or a document reference.")] string Locator,
    [property: JsonPropertyOrder(6)][property: Description("The passage that supports the statement, quoted exactly. For an uploaded document it must occur verbatim in that document.")] string ExactPassage,
    [property: JsonPropertyOrder(7)][property: Description("When the source was read, as an ISO 8601 date and time with offset.")] DateTimeOffset RetrievedAt,
    [property: JsonPropertyOrder(1)][property: Description("Publication or publisher of the source; null when unknown.")] string? Publication = null,
    [property: JsonPropertyOrder(2)][property: Description("Publication date as YYYY-MM-DD; null when unknown.")] DateOnly? PublishedOn = null,
    [property: JsonPropertyOrder(5)][property: Description("Where in the source the passage is, such as a page or section; null when not given.")] string? PassageLocation = null,
    [property: JsonPropertyOrder(4)][property: Description("Document ID of the uploaded Index document the passage comes from; null for an external source. The document must be in sourceIds.")] string? DocumentId = null)
{
    /// <summary>
    /// Reports malformed upload identities using the input field rather than a nested constructor parameter.
    /// </summary>
    /// <exception cref="ArgumentNullException">A required citation string is null.</exception>
    /// <exception cref="ArgumentException">A citation string is blank or the document input is invalid.</exception>
    public SourceReference ToDomain()
    {
        DocumentId? identity = null;
        if (DocumentId is not null)
        {
            try
            {
                identity = new DocumentId(DocumentId);
            }
            catch (ArgumentException error)
            {
                throw new ArgumentException("The document identity is invalid.", "documentId", error);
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

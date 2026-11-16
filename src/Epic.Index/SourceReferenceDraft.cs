using System.Text.Json.Serialization;
using Epic.Index.Domain;

namespace Epic.Index;

/// <summary>
/// Keeps citation wire fields separate from the validated domain identity.
/// </summary>
public sealed record SourceReferenceDraft(
    [property: JsonPropertyOrder(0)] string Title,
    [property: JsonPropertyOrder(3)] string Locator,
    [property: JsonPropertyOrder(6)] string ExactPassage,
    [property: JsonPropertyOrder(7)] DateTimeOffset RetrievedAt,
    [property: JsonPropertyOrder(1)] string? Publication = null,
    [property: JsonPropertyOrder(2)] DateOnly? PublishedOn = null,
    [property: JsonPropertyOrder(5)] string? PassageLocation = null,
    [property: JsonPropertyOrder(4)] string? DocumentId = null)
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

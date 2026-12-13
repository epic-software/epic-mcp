using Epic.Index;
using Epic.Mcp;

namespace Epic.Modules.Index.SchemaText;

/// <summary>
/// Holds what a model reads for the members of the records in <c>Epic.Index/Dossiers/SourceReferenceDraft.cs</c>.
/// </summary>
internal static class SourceReferenceDraftSchemaText
{
    /// <summary>
    /// Gets the text per member.
    /// </summary>
    internal static SchemaDescriptions Descriptions { get; } = new()
    {
        { (SourceReferenceDraft value) => value.Title, "Title of the source." },
        { (SourceReferenceDraft value) => value.Locator, "Where the source can be found, such as a URL or a document reference." },
        { (SourceReferenceDraft value) => value.ExactPassage, "The passage that supports the statement, quoted exactly. For an uploaded document it must occur verbatim in that document." },
        { (SourceReferenceDraft value) => value.RetrievedAt, "When the source was read, as an ISO 8601 date and time with offset." },
        { (SourceReferenceDraft value) => value.Publication, "Publication or publisher of the source; null when unknown." },
        { (SourceReferenceDraft value) => value.PublishedOn, "Publication date as YYYY-MM-DD; null when unknown." },
        { (SourceReferenceDraft value) => value.PassageLocation, "Where in the source the passage is, such as a page or section; null when not given." },
        { (SourceReferenceDraft value) => value.DocumentId, "Document ID of the uploaded Index document the passage comes from; null for an external source. The document must be in sourceIds." }
    };
}

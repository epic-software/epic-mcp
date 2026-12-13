using Epic.Index.Domain;

namespace Epic.Index.Data.Remote.Api;

/// <summary>
/// Tells whether what an answer says of a document can be said of one.
/// </summary>
/// <remarks>
/// A host chooses the ID of an upload, and a caller puts that ID into the address of the document and into a dossier.
/// One of another form names no document in either place, and one with a slash makes the address of something else.
/// </remarks>
internal static class DocumentAnswers
{
    internal static bool IsComplete(IndexSourcesPage page) => page.Folders.All(static folder => folder is not null)
        && page.Documents.All(static document => document is not null && Describes(document.Id, document.Size));

    internal static bool IsComplete(AdmitDocumentResult result) => Describes(result.Document.Id, result.Document.Size);

    internal static bool IsComplete(UploadResult result) => Describes(result.Receipt.DocumentId, result.Receipt.Size);

    /// <summary>
    /// Tells whether an ID and a size are those that a document can have.
    /// </summary>
    internal static bool Describes(string id, long size) => size is >= 0 and <= MarkdownDocument.MaximumSize && IsId(id);

    /// <summary>
    /// Tells whether a text is the ID of a document, by the rule of the domain.
    /// </summary>
    /// <param name="id">The text, or <see langword="null"/> where an answer has no value between its values.</param>
    internal static bool IsId(string? id)
    {
        if (id is null)
        {
            return false;
        }

        try
        {
            _ = new DocumentId(id);
            return true;
        }
        catch (IndexRuleException)
        {
            return false;
        }
    }
}

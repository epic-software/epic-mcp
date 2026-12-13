using Epic.Index.Domain;

namespace Epic.Index;

/// <summary>
/// Extends <see cref="MarkdownDocument"/> with a copy under another identity.
/// </summary>
internal static class MarkdownDocumentExtensions
{
    /// <summary>
    /// Gives an admitted document another identity and keeps the rest of it.
    /// </summary>
    /// <param name="document">The document, whose metadata was admitted before.</param>
    /// <param name="candidateId">The identity to try.</param>
    /// <returns>The same document under that identity.</returns>
    internal static MarkdownDocument Under(this MarkdownDocument document, DocumentId candidateId) =>
        MarkdownDocument.Create(candidateId, document.OriginalFileName, document.Size, document.Title, document.Description);
}

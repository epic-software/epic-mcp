using Epic.Index;

namespace Epic.Modules.Index.Pairing;

/// <summary>
/// Reads from a listed document what goes with it to another place.
/// </summary>
internal static class IndexDocumentExtensions
{
    private const string Ending = ".md";

    /// <summary>
    /// Gets the title to send with the document.
    /// </summary>
    /// <remarks>
    /// A document that was uploaded without a title has the filename without its ending as its title, and a listing does
    /// not tell the two apart. A filename may be longer than a title may be, so such a title is refused when it is sent
    /// as one. It is left out instead, and the other place derives the same title from the same filename.
    /// </remarks>
    /// <param name="document">The document as a place lists it.</param>
    /// <returns>The title, or <see langword="null"/> when it is the filename without its ending.</returns>
    internal static string? TitleToSend(this IndexDocument document)
    {
        ArgumentNullException.ThrowIfNull(document);
        string fileName = document.OriginalFileName;
        return fileName.EndsWith(Ending, StringComparison.OrdinalIgnoreCase)
            && string.Equals(document.Title, fileName[..^Ending.Length], StringComparison.Ordinal)
                ? null
                : document.Title;
    }
}

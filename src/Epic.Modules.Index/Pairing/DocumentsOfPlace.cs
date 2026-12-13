using Epic.Index;
using Epic.Index.Domain;

namespace Epic.Modules.Index.Pairing;

/// <summary>
/// Finds the documents of one place by their ID, and by the folder name and the filename that an index holds once.
/// </summary>
/// <remarks>
/// Names are compared as the store compares them, without regard to case. An entry that repeats the key of an earlier
/// entry is passed over, as <see cref="IndexComparer"/> says.
/// </remarks>
internal sealed class DocumentsOfPlace
{
    private readonly Dictionary<Guid, IndexFolder> _folders;
    private readonly Dictionary<(string Folder, string FileName), IndexDocument> _byName;

    /// <summary>
    /// Creates the lookups over what a place lists.
    /// </summary>
    /// <param name="folders">The folders that the place lists of the index.</param>
    /// <param name="documents">The documents that the place lists of the index.</param>
    internal DocumentsOfPlace(IReadOnlyList<IndexFolder> folders, IReadOnlyList<IndexDocument> documents)
    {
        ArgumentNullException.ThrowIfNull(folders);
        ArgumentNullException.ThrowIfNull(documents);
        _folders = IndexComparer.FirstByKey(folders, folder => folder.Id);
        ById = IndexComparer.FirstByKey(documents, document => document.Id, StringComparer.Ordinal);
        _byName = IndexComparer.FirstByKey(ById.Values, document => NameKey(FolderOf(document), document.OriginalFileName));
    }

    /// <summary>
    /// Gets the documents of the place by their ID.
    /// </summary>
    internal IReadOnlyDictionary<string, IndexDocument> ById { get; }

    /// <summary>
    /// Names the folder of a document.
    /// </summary>
    /// <param name="document">A document of the place.</param>
    /// <returns>
    /// The name of its folder. A storage lists the folder of every document. Should one be missing, the name is empty,
    /// an admission refuses it and the document is left.
    /// </returns>
    internal string FolderOf(IndexDocument document) => _folders.GetValueOrDefault(document.FolderId)?.Name ?? "";

    /// <summary>
    /// Finds the document that the place holds under a folder name and a filename.
    /// </summary>
    /// <param name="folder">The name of the folder, in any case.</param>
    /// <param name="fileName">The filename, in any case.</param>
    /// <returns>The document, or <see langword="null"/> when the place holds none under them.</returns>
    internal IndexDocument? Named(string folder, string fileName) => _byName.GetValueOrDefault(NameKey(folder, fileName));

    private static (string Folder, string FileName) NameKey(string folder, string fileName) =>
        (IndexNameKey.Write(folder), IndexNameKey.Write(fileName));
}

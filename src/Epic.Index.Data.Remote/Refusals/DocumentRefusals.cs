using Epic.Index.Data.Remote.Api;

namespace Epic.Index.Data.Remote.Refusals;

/// <summary>
/// What local Epic says when a host refuses an operation on a document beyond the first slice.
/// </summary>
internal static class DocumentRefusals
{
    internal static IndexApiRefusals ReadOriginal { get; } = new(
        "The host refused the values of this read. Check the workspace ID, the index key and the document ID.",
        "The host does not have this document in this index.",
        "The host could not give this document in its present state. Read it again.");

    internal static IndexApiRefusals Admit { get; } = new(
        "The host refused the values of this document. Check its ID, its folder name, its filename, its title, its description and its content.",
        "The host does not have this index, or no folder with that name in it.",
        "The host holds other content under this document ID, or another document with this filename in that folder.",
        "The host did not confirm this document, so local Epic does not know whether it was stored. Repeat it with the same ID and the same "
        + "content: a document that was stored is not stored twice.")
    {
        ConflictsByMember = new Dictionary<string, string>
        {
            [AdmitDocumentConflicts.DocumentId] = "The host holds other content under this document ID.",
            [AdmitDocumentConflicts.FileName] = "The host holds another document with this filename in that folder."
        }
    };
}

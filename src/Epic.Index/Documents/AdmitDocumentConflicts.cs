using Epic.Index.Domain;

namespace Epic.Index;

/// <summary>
/// Names the two ways in which the admission of a document can conflict with what a storage holds.
/// </summary>
/// <remarks>
/// The names are the values of <see cref="IndexConflictException.Member"/>. They are part of the Index API: a host
/// states them in the member <c>member</c> of a refusal.
/// </remarks>
public static class AdmitDocumentConflicts
{
    /// <summary>
    /// The document ID holds other content.
    /// </summary>
    public const string DocumentId = "documentId";

    /// <summary>
    /// Another document has the filename in the folder.
    /// </summary>
    public const string FileName = "fileName";
}

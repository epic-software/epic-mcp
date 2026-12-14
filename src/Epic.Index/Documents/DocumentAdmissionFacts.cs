namespace Epic.Index;

/// <summary>
/// What a storage retains that decides whether a document may be stored.
/// </summary>
/// <param name="Index">The index the caller names, or null when the workspace has none under that key.</param>
/// <param name="Retained">The document the index holds under the identity of the new one, or null when the identity is free.</param>
/// <param name="FolderId">The retained folder that the caller chose or named, or null when the index has no such folder.</param>
/// <param name="FileNameTaken">Whether that folder holds a document under the filename of the new one.</param>
public sealed record DocumentAdmissionFacts(IndexEntry? Index, RetainedDocument? Retained, Guid? FolderId, bool FileNameTaken);

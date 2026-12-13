using Epic.Index.Domain;

namespace Epic.Index;

/// <summary>
/// Asks a storage to hold a document under the ID it has in another storage.
/// </summary>
/// <remarks>
/// A document has one ID in every storage that holds it, because a dossier names its sources by that ID. The folder is
/// named and not identified: each storage keeps folder IDs of its own, and a folder name is unique in an index.
/// </remarks>
/// <param name="Destination">The index that takes the document.</param>
/// <param name="DocumentId">The ID of the document, eight lowercase characters.</param>
/// <param name="Folder">The name of the folder that holds the document. The folder must exist.</param>
/// <param name="FileName">A Windows-safe filename ending in <c>.md</c>.</param>
/// <param name="Title">The document title, or null to use the filename without its extension.</param>
/// <param name="Description">The document description, or null for none.</param>
/// <param name="ContentBase64">The original bytes of the document, base64-encoded.</param>
public sealed record AdmitDocumentCommand(IndexDestination Destination, string DocumentId, string Folder, string FileName, string? Title,
    string? Description, string ContentBase64);

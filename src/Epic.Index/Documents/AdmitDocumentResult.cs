namespace Epic.Index;

/// <summary>
/// Reports a document that a storage holds under an ID a caller gave.
/// </summary>
/// <param name="Document">The document as the storage holds it, with the folder ID of that storage.</param>
/// <param name="Created">True when this call stored the document; false when the ID already held the same content.</param>
public sealed record AdmitDocumentResult(IndexDocument Document, bool Created);

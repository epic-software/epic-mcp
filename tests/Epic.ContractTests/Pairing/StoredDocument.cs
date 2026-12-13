using Epic.Index;

namespace Epic.ContractTests.Pairing;

/// <summary>
/// Keeps a document of an <see cref="InMemoryPlace"/> with its bytes.
/// </summary>
/// <param name="Document">The document as the place lists it.</param>
/// <param name="Bytes">Its bytes as uploaded.</param>
internal sealed record StoredDocument(IndexDocument Document, byte[] Bytes);

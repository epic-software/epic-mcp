namespace Epic.Index;

/// <summary>
/// A document as a storage retains it, with what its bytes must match.
/// </summary>
/// <param name="Document">The metadata of the document as callers see it. Its size is the length of the bytes.</param>
/// <param name="Digest">The SHA-256 digest of the bytes, as uppercase hexadecimal.</param>
public sealed record RetainedDocument(IndexDocument Document, string Digest);

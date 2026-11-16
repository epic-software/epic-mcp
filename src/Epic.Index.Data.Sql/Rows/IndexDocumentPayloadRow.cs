namespace Epic.Index.Data.Sql.Rows;

/// <summary>
/// Stores exact uploaded bytes under the immutable document identity.
/// </summary>
internal sealed record IndexDocumentPayloadRow(string WorkspaceId, string IndexKey, string DocumentId, byte[] MarkdownBytes);

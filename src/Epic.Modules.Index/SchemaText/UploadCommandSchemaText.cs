using Epic.Index;
using Epic.Mcp;

namespace Epic.Modules.Index.SchemaText;

/// <summary>
/// Holds what a model reads for the members of the records in <c>Epic.Index/Documents/UploadCommand.cs</c>.
/// </summary>
internal static class UploadCommandSchemaText
{
    /// <summary>
    /// Gets the text per member.
    /// </summary>
    internal static SchemaDescriptions Descriptions { get; } = new()
    {
        { (IndexDestination value) => value.WorkspaceId, "ID of the workspace that owns the index." },
        { (IndexDestination value) => value.ShortKey, "Key of the index within its workspace." },

        { (UploadReceipt value) => value.UploadId, "The upload ID the caller sent." },
        { (UploadReceipt value) => value.Destination, "The index the document was stored in." },
        { (UploadReceipt value) => value.DocumentId, "Document ID of the stored document. Pass it as documentId to index_document_read." },
        { (UploadReceipt value) => value.FolderId, "ID of the folder that holds the document." },
        { (UploadReceipt value) => value.OriginalFileName, "Filename the document was stored under." },
        { (UploadReceipt value) => value.Size, "Size of the stored file in bytes." },

        { (UploadResult value) => value.Receipt, "Receipt of the stored upload. It is an acknowledgement; read index_sources for the current title and description." },
        { (UploadResult value) => value.Created, "True when this call stored the document; false when an earlier call with the same upload ID already did." }
    };
}

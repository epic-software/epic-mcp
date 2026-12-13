using Epic.Index;
using Epic.Mcp;

namespace Epic.Modules.Index.SchemaText;

/// <summary>
/// Holds what a model reads for the members of the records in <c>Epic.Index/Records/IndexRecords.cs</c>.
/// </summary>
/// <remarks>
/// The catalog, the sources and the saved summary of that file are not here: a tool returns each of them in a record of
/// this module, which carries its own text.
/// </remarks>
internal static class IndexRecordsSchemaText
{
    /// <summary>
    /// Gets the text per member.
    /// </summary>
    internal static SchemaDescriptions Descriptions { get; } = new()
    {
        { (IndexWorkspace value) => value.Id, "Workspace ID. Pass it as workspaceId to the Index tools." },
        { (IndexWorkspace value) => value.Code, "Short code of the workspace." },
        { (IndexWorkspace value) => value.Name, "Display name of the workspace." },

        { (IndexEntry value) => value.WorkspaceId, "ID of the workspace that owns the index." },
        { (IndexEntry value) => value.ShortKey, "Key of the index within its workspace. Pass it as shortKey to the Index tools." },
        { (IndexEntry value) => value.Title, "Display title of the index." },
        { (IndexEntry value) => value.Description, "What the index collects; empty when none was given." },

        { (IndexFolder value) => value.Id, "Folder ID. Pass it as folderId to an upload." },
        { (IndexFolder value) => value.WorkspaceId, "ID of the workspace that owns the index." },
        { (IndexFolder value) => value.IndexKey, "Key of the index that holds the folder." },
        { (IndexFolder value) => value.Name, "Name of the folder, unique in the index without regard to case." },

        { (IndexDocument value) => value.Id, "Document ID, eight lowercase characters. Pass it as documentId to read the document." },
        { (IndexDocument value) => value.FolderId, "ID of the folder that holds the document." },
        { (IndexDocument value) => value.Title, "Current title of the document." },
        { (IndexDocument value) => value.Description, "Current description of the document; empty when none is set." },
        { (IndexDocument value) => value.Size, "Size of the uploaded file in bytes." },
        { (IndexDocument value) => value.OriginalFileName, "Filename the document was uploaded with." },

        { (IndexSummaryReservation value) => value.RequestId, "Summary request ID. Pass it as requestId to index_document_summary_read and index_document_summary_save." },
        { (IndexSummaryReservation value) => value.SuggestTitle, "True when the saved summary may also replace the document title." },

        { (IndexSummaryStatus value) => value.Completed, "True once a summary was saved for the request." },
        { (IndexSummaryStatus value) => value.Title, "Current title of the document." },
        { (IndexSummaryStatus value) => value.Description, "Current description of the document; the saved summary once the request is completed." }
    };
}

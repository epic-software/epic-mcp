using Epic.Mcp;

namespace Epic.Modules.Index.SchemaText;

/// <summary>
/// Collects what a model reads for the members of the records the Index tools take and return.
/// </summary>
/// <remarks>
/// The records live in contract and application projects, which carry no text for a model. Each table names
/// the records of one source file.
/// </remarks>
internal static class IndexSchemaText
{
    /// <summary>
    /// Gets the text of every table, for registering the module's tools.
    /// </summary>
    internal static SchemaDescriptions Descriptions { get; } = new()
    {
        DossierActivitySchemaText.Descriptions,
        DossierRecordsSchemaText.Descriptions,
        IndexRecordsSchemaText.Descriptions,
        SourceReferenceDraftSchemaText.Descriptions,
        UploadCommandSchemaText.Descriptions
    };
}

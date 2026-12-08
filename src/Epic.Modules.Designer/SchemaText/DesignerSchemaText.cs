using Epic.Mcp;

namespace Epic.Modules.Designer.SchemaText;

/// <summary>
/// Collects what a model reads for the members of the records the Designer tools take and return.
/// </summary>
/// <remarks>
/// The records live in contract and application projects, which carry no text for a model. Each table names
/// the records of one source file.
/// </remarks>
internal static class DesignerSchemaText
{
    /// <summary>
    /// Gets the text of every table, for registering the module's tools.
    /// </summary>
    internal static SchemaDescriptions Descriptions { get; } = new()
    {
        DefinitionsSchemaText.Descriptions,
        ImplementationEvidenceSchemaText.Descriptions,
        RequirementsSchemaText.Descriptions,
        WorkflowsSchemaText.Descriptions,
        ScenarioCreationSchemaText.Descriptions,
        WorkItemsSchemaText.Descriptions
    };
}

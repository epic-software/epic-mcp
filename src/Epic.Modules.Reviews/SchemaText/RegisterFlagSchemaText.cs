using Epic.Reviews;
using Epic.Mcp;

namespace Epic.Modules.Reviews.SchemaText;

/// <summary>
/// Holds what a model reads for the members of the records in <c>Epic.Reviews/RegisterFlag.cs</c>.
/// </summary>
internal static class RegisterFlagSchemaText
{
    /// <summary>
    /// Gets the text per member.
    /// </summary>
    internal static SchemaDescriptions Descriptions { get; } = new()
    {
        { (RegisterFlag value) => value.FlagId, "Stable caller-generated Flag ID. The initial evidence revision ID is flag- followed by this ID." },
        { (RegisterFlag value) => value.WorkspaceId, "ID of the workspace the repository is registered in, from workspace_catalog." },
        { (RegisterFlag value) => value.RepositoryId, "ID of the registered repository you reviewed, from workspace_catalog." },
        { (RegisterFlag value) => value.Title, "Short title of the concern." },
        { (RegisterFlag value) => value.ShortDescription, "State the concern and its concrete consequence." },
        { (RegisterFlag value) => value.RaisedBy, "Identify who raised the Flag." },
        { (RegisterFlag value) => value.Commit, "Full Git commit SHA where the concern was found." },
        { (RegisterFlag value) => value.Evidence, "Supply all available fields. Include the chain of events and reproduction plan whenever the evidence supports them." },
        { (RegisterFlag value) => value.Severity, "Choose Critical, High, Medium or Low. Use Medium when impact is uncertain." },
        { (RegisterFlag value) => value.ReportMarkdown, "Include the full review report if available." },
        { (RegisterFlag value) => value.Branch, "Git branch where the concern was found, when known. Omit or use null for a detached checkout with no known branch." },

        { (RegisteredFlag value) => value.Id, "Retained ID of the Flag; the flagId that was sent." },
        { (RegisteredFlag value) => value.DisplayId, "Display ID people use, such as FLG-0001." },
        { (RegisteredFlag value) => value.Status, "State of the Flag: Raised until a person decides it." },
        { (RegisteredFlag value) => value.Title, "Short title of the concern." },
        { (RegisteredFlag value) => value.Severity, "Critical, High, Medium or Low." },
        { (RegisteredFlag value) => value.RevisionId, "ID of the evidence revision the Flag was raised with." }
    };
}

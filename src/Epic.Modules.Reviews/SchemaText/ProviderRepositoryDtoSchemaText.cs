using Epic.Workspace.Contracts;
using Epic.Mcp;

namespace Epic.Modules.Reviews.SchemaText;

/// <summary>
/// Holds what a model reads for the members of the records in <c>Epic.Workspace.Contracts/ProviderRepositoryDto.cs</c>.
/// </summary>
internal static class ProviderRepositoryDtoSchemaText
{
    /// <summary>
    /// Gets the text per member.
    /// </summary>
    internal static SchemaDescriptions Descriptions { get; } = new()
    {
        { (ProviderRepositoryDto value) => value.Provider, "Provider of the repository: ado for Azure DevOps or github for GitHub." },
        { (ProviderRepositoryDto value) => value.Organization, "Organization or account that owns the repository at the provider." },
        { (ProviderRepositoryDto value) => value.NativeRepositoryId, "The provider's own ID of the repository." }
    };
}

using Epic.Designer.Contracts;
using Epic.Mcp;

namespace Epic.Modules.Designer.SchemaText;

/// <summary>
/// Holds what a model reads for the members of the records in <c>Epic.Designer.Contracts/WorkItems.cs</c>.
/// </summary>
internal static class WorkItemsSchemaText
{
    /// <summary>
    /// Gets the text per member.
    /// </summary>
    internal static SchemaDescriptions Descriptions { get; } = new()
    {
        { (WorkItemSummary value) => value.ExternalId, "The provider's ID of the work item." },
        { (WorkItemSummary value) => value.DisplayKey, "Short key a person recognizes the work item by." },
        { (WorkItemSummary value) => value.Title, "Title of the work item, as written at the provider." },
        { (WorkItemSummary value) => value.Url, "Web address of the work item at the provider." },
        { (WorkItemSummary value) => value.Organization, "Organization or owner at the provider." },

        { (WorkItemLinkDetail value) => value.ReferenceId, "Reference ID. Pass it as referenceId to unlink the work item." },
        { (WorkItemLinkDetail value) => value.Item, "The work item as the provider reports it now; null when the caller cannot read it." },

        { (WorkItemProviderConnection value) => value.Id, "Provider connection ID. Pass it as providerConnectionId to link a work item." },
        { (WorkItemProviderConnection value) => value.Provider, "The provider, such as GitHub or AzureDevOps." },
        { (WorkItemProviderConnection value) => value.ServiceUrl, "Base URL of the provider." }
    };
}

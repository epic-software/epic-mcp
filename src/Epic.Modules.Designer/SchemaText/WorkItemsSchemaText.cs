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
        { (WorkItemLinkDetail value) => value.Item, "The work item as the provider reports it now, or as recorded when recorded is present; null when the caller cannot read it." },
        { (WorkItemLinkDetail value) => value.Recorded, "Only on a link that is shown as it was recorded: when, by whom, and at which provider. The host checked no provider." },
        { (WorkItemLinkDetail value) => value.Note, "Only in the answer to a link: what it changed for other links of the same work item." },

        { (RecordedWorkItem value) => value.Provider, "The provider, such as AzureDevOps." },
        { (RecordedWorkItem value) => value.ServiceUrl, "Base URL of the provider." },
        { (RecordedWorkItem value) => value.RecordedAtUtc, "When the work item was last linked, in UTC. Its title is the title of that moment." },
        { (RecordedWorkItem value) => value.RecordedBy, "Who linked it then." },

        { (WorkItemProviderConnection value) => value.Id, "Provider connection ID. Pass it as providerConnectionId to link a work item." },
        { (WorkItemProviderConnection value) => value.Provider, "The provider, such as GitHub or AzureDevOps." },
        { (WorkItemProviderConnection value) => value.ServiceUrl, "Base URL of the provider." }
    };
}

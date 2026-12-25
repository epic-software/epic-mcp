namespace Epic.Designer.Requests;

/// <summary>
/// The fields of a request that links a work item, as a PC resolved it at the provider.
/// </summary>
/// <param name="Provider">The provider, such as AzureDevOps.</param>
/// <param name="ServiceUrl">Base URL of the provider.</param>
/// <param name="ExternalId">The provider's ID of the work item.</param>
/// <param name="DisplayKey">Short key a person recognizes the work item by.</param>
/// <param name="Title">Title of the work item at this moment.</param>
/// <param name="Url">Web address of the work item, below the service URL.</param>
/// <param name="Organization">Organization or owner at the provider.</param>
public sealed record WorkItemInput(string Provider, string ServiceUrl, string ExternalId, string DisplayKey, string Title, string Url,
    string Organization);

namespace Epic.Designer.Domain;

/// <summary>
/// Retains a provider-verified identity shared by the workspace's work-item links.
/// </summary>
public sealed record WorkItemReference(Guid WorkspaceId, Guid Id, Guid ProviderConnectionId, string ExternalId, string Title)
{
    /// <summary>
    /// What a reader needs to show the item where no provider connection stands behind the reference; null otherwise.
    /// </summary>
    public WorkItemOrigin? Origin { get; init; }
}

/// <summary>
/// Retains the provider service and the address of a work item as they were at its last link.
/// </summary>
/// <param name="Provider">The name of the provider.</param>
/// <param name="ServiceUrl">The base URL of the provider.</param>
/// <param name="DisplayKey">The short key a person recognizes the item by.</param>
/// <param name="Url">The web address of the item.</param>
/// <param name="Organization">The organization of the item at the provider.</param>
/// <param name="RecordedAtUtc">When the item was last linked.</param>
/// <param name="RecordedBy">Who linked it then, or null when that was not recorded.</param>
public sealed record WorkItemOrigin(string Provider, string ServiceUrl, string DisplayKey, string Url, string Organization, DateTimeOffset RecordedAtUtc,
    string? RecordedBy = null);

/// <summary>
/// Associates a reference with one scenario independently of its requirements.
/// </summary>
public sealed record ScenarioWorkItemLink(Guid WorkspaceId, string DomainId, string ScenarioId, Guid WorkItemReferenceId);

/// <summary>
/// Keeps related work with the requirement wherever its wording is adopted.
/// </summary>
public sealed record RequirementWorkItemLink(Guid WorkspaceId, string RequirementId, Guid WorkItemReferenceId);

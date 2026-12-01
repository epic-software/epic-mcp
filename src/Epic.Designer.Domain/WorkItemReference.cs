namespace Epic.Designer.Domain;

/// <summary>
/// Retains a provider-verified identity shared by the workspace's work-item links.
/// </summary>
public sealed record WorkItemReference(Guid WorkspaceId, Guid Id, Guid ProviderConnectionId, string ExternalId, string Title);

/// <summary>
/// Associates a reference with one scenario independently of its requirements.
/// </summary>
public sealed record ScenarioWorkItemLink(Guid WorkspaceId, string DomainId, string ScenarioId, Guid WorkItemReferenceId);

/// <summary>
/// Keeps related work with the requirement wherever its wording is adopted.
/// </summary>
public sealed record RequirementWorkItemLink(Guid WorkspaceId, string RequirementId, Guid WorkItemReferenceId);

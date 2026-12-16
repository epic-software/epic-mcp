namespace Epic.Designer.Addresses;

/// <summary>
/// Names a domain, as its address <c>epic://designer/{workspaceId}/domains/{domainId}</c> does.
/// </summary>
/// <param name="WorkspaceId">ID of the workspace that owns the domain.</param>
/// <param name="DomainId">ID of the domain.</param>
public sealed record DesignerDomainTarget(Guid WorkspaceId, string DomainId);

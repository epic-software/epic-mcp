namespace Epic.Designer.Addresses;

/// <summary>
/// Names the relationship at a role of its source concept, as its address
/// <c>…/domains/{domainId}/relationships/{sourceId}/{role}</c> does. The role may be free.
/// </summary>
/// <param name="WorkspaceId">ID of the workspace that owns the domain.</param>
/// <param name="DomainId">ID of the domain that owns both concepts.</param>
/// <param name="SourceId">ID of the concept that holds the role.</param>
/// <param name="Role">The role on the source concept.</param>
public sealed record DesignerRelationshipTarget(Guid WorkspaceId, string DomainId, string SourceId, string Role);

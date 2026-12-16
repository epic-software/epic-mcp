namespace Epic.Designer.Addresses;

/// <summary>
/// Names a concept, as its address <c>…/domains/{domainId}/concepts/{conceptId}</c> does.
/// </summary>
/// <param name="WorkspaceId">ID of the workspace that owns the domain.</param>
/// <param name="DomainId">ID of the domain that owns the concept.</param>
/// <param name="ConceptId">ID of the concept.</param>
public sealed record DesignerConceptTarget(Guid WorkspaceId, string DomainId, string ConceptId);

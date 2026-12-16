namespace Epic.Designer.Addresses;

/// <summary>
/// Names a field, as its address <c>…/concepts/{conceptId}/fields/{fieldId}</c> does.
/// </summary>
/// <param name="WorkspaceId">ID of the workspace that owns the domain.</param>
/// <param name="DomainId">ID of the domain that owns the concept.</param>
/// <param name="ConceptId">ID of the concept that owns the field.</param>
/// <param name="FieldId">ID of the field.</param>
public sealed record DesignerFieldTarget(Guid WorkspaceId, string DomainId, string ConceptId, string FieldId);

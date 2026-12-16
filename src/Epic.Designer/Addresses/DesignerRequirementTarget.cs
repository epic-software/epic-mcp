namespace Epic.Designer.Addresses;

/// <summary>
/// Names a shared requirement, as its address <c>epic://designer/{workspaceId}/requirements/{requirementId}</c> does.
/// </summary>
/// <param name="WorkspaceId">ID of the workspace that owns the requirement.</param>
/// <param name="RequirementId">ID of the requirement, as the address gives it. Designer ignores its letter case.</param>
public sealed record DesignerRequirementTarget(Guid WorkspaceId, string RequirementId);

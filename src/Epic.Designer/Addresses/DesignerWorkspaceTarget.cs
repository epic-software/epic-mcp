namespace Epic.Designer.Addresses;

/// <summary>
/// Names a workspace, as its address <c>epic://designer/{workspaceId}</c> does.
/// </summary>
/// <param name="WorkspaceId">ID of the workspace.</param>
public sealed record DesignerWorkspaceTarget(Guid WorkspaceId);

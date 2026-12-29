namespace Epic.Designer.Addresses;

/// <summary>
/// The Git source that an address names.
/// </summary>
/// <param name="WorkspaceId">ID of the workspace that owns the source.</param>
/// <param name="SourceId">ID of the source.</param>
public sealed record DesignerSourceTarget(Guid WorkspaceId, Guid SourceId);

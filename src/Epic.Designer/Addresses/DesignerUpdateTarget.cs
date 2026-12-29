namespace Epic.Designer.Addresses;

/// <summary>
/// The recorded implementation update that an address names.
/// </summary>
/// <param name="WorkspaceId">ID of the workspace that owns the update.</param>
/// <param name="UpdateId">ID of the update.</param>
public sealed record DesignerUpdateTarget(Guid WorkspaceId, Guid UpdateId);

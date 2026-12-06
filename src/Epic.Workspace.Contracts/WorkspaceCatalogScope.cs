namespace Epic.Workspace.Contracts;

/// <summary>
/// Keeps independently loaded catalog consumers within the same installation scope.
/// </summary>
public static class WorkspaceCatalogScope
{
    /// <summary>
    /// Preserves the organization identity used by existing catalog registrations.
    /// </summary>
    public static readonly Guid OrganizationId = new("99b7162e-af26-46ca-90bf-1c4b4363538a");

    /// <summary>
    /// Defaults the opening only when the catalog contains exactly one available workspace.
    /// </summary>
    /// <typeparam name="TWorkspace">The workspace projection available to the caller.</typeparam>
    /// <param name="workspaces">The access-filtered catalog, or null when it could not be read.</param>
    public static TWorkspace? ImplicitWorkspace<TWorkspace>(TWorkspace[]? workspaces) where TWorkspace : class =>
        workspaces is [var workspace] ? workspace : null;
}

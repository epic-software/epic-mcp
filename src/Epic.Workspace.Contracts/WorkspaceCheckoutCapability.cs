namespace Epic.Workspace.Contracts;

/// <summary>
/// Identifies the Workspace capability consumed when another module requests a checkout write.
/// </summary>
public static class WorkspaceCheckoutCapability
{
    /// <summary>
    /// Names the operator grant required to change a managed checkout on disk.
    /// </summary>
    public const string Action = "workspace.checkout";
}

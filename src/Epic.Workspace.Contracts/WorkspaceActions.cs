namespace Epic.Workspace.Contracts;

/// <summary>
/// Names the permissions Workspace grants its consumers for scoped reads and writes.
/// </summary>
public static class WorkspaceActions
{
    /// <summary>
    /// Reads workspace-owned work, repository metadata and context links.
    /// </summary>
    public const string Read = "workspace.read";

    /// <summary>
    /// Creates or changes workspace-owned state, including setup and context links.
    /// </summary>
    public const string Write = "workspace.write";

    /// <summary>
    /// Allows writes to a managed repository or worktree on disk.
    /// </summary>
    public const string Checkout = "workspace.checkout";

    /// <summary>
    /// Previews, confirms, and recovers workspace deletion through the loopback management UI.
    /// </summary>
    public const string Delete = "workspace.delete";
}

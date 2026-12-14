using Epic.Mcp;

namespace Epic.Modules.WorkspaceCatalog;

/// <summary>
/// Names the capability action the WorkspaceCatalog module declares and demands.
/// </summary>
internal static class WorkspaceCatalogActions
{
    /// <summary>
    /// Reads the installation's workspaces and registered repositories.
    /// </summary>
    internal const string Read = "workspace-catalog.read";
}

/// <summary>
/// Applies the WorkspaceCatalog module's failure policy to its tool.
/// </summary>
internal static class WorkspaceCatalogToolEnvelope
{
    /// <summary>
    /// Shared envelope: the catalog read names no failures of its own, so only a denied capability or a spent budget becomes a tool error.
    /// </summary>
    internal static ToolEnvelope Instance { get; } = new("Workspace catalog access is not authorized.", _ => null);
}

using Epic.Infra.Hosted.Addressing;
using Epic.Mcp;
using Epic.Mcp.Hosting;
using Epic.Modules.Designer;
using Epic.Modules.Index;
using Epic.Modules.Reviews;
using Epic.Modules.Workspace;
using Epic.Modules.WorkspaceCatalog;

namespace Epic.Mcp.Host;

/// <summary>
/// Keeps the release's built-in composition explicit and compiler checked.
/// </summary>
public static class ModuleCatalog
{
    /// <summary>
    /// Orders dependencies before consumers without runtime discovery or a graph resolver.
    /// </summary>
    public static IReadOnlyList<ModuleRegistration> Registrations { get; } = ForApp(["workspace"], null);

    internal static IReadOnlyList<ModuleRegistration> ForApp(string[] enabled, string? defaultModule, HostSettings? hosted = null) => Array.AsReadOnly<ModuleRegistration>(
    [
        new(WorkspaceModule.ModuleId, [], () => new WorkspaceModule(enabled, defaultModule)),
        new(IndexModule.ModuleId, [WorkspaceModule.ModuleId], () => new IndexModule(hosted)),
        new(WorkspaceCatalogModule.ModuleId, [WorkspaceModule.ModuleId], () => new WorkspaceCatalogModule()),
        new(ReviewsModule.ModuleId, [WorkspaceModule.ModuleId, WorkspaceCatalogModule.ModuleId], () => new ReviewsModule()),
        new(DesignerModule.ModuleId, [WorkspaceModule.ModuleId], () => new DesignerModule())
    ]);
}

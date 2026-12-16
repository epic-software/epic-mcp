using Epic.Infra.Hosted.Addressing;
using Epic.Mcp;
using Epic.Mcp.Hosting;
using Epic.Modules.Backlog;
using Epic.Modules.Backlog.Composition;
using Epic.Modules.Designer;
using Epic.Modules.Designer.Composition;
using Epic.Modules.Index;
using Epic.Modules.Index.Composition;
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
    /// <param name="databasePath">
    /// The absolute path of the database that every module with storage is composed on. The program resolves it
    /// once at start; no module reads it from the process.
    /// </param>
    /// <returns>The registrations of the release, with the default app configuration of a standalone installation.</returns>
    public static IReadOnlyList<ModuleRegistration> Registrations(string databasePath) => ForApp(["workspace"], null, databasePath);

    // Only the Index view reads from the host itself, so an installation without it keeps the resource of a standalone one.
    // The resource declares the origin as a browser writes it, the same text that the launch of the Index view hands the app.
    internal static IReadOnlyList<ModuleRegistration> ForApp(string[] enabled, string? defaultModule, string databasePath, HostSettings? hosted = null, string? reviewKey = null, string? reviewModel = null, string? reviewCodex = null) => Array.AsReadOnly<ModuleRegistration>(
    [
        new(WorkspaceModule.ModuleId, [], () => new WorkspaceModule(databasePath, enabled, defaultModule, indexConnected: hosted is not null,
            hostOrigin: enabled.Contains(IndexModule.ModuleId) ? hosted?.Address.BrowserOrigin : null)),
        new(IndexModule.ModuleId, [WorkspaceModule.ModuleId], () => LocalIndexModule.Create(databasePath, hosted)),
        new(WorkspaceCatalogModule.ModuleId, [WorkspaceModule.ModuleId], () => new WorkspaceCatalogModule()),
        new(ReviewsModule.ModuleId, [WorkspaceModule.ModuleId, WorkspaceCatalogModule.ModuleId], () => new ReviewsModule(databasePath, hosted, reviewKey, reviewModel, reviewCodex)),
        new(DesignerModule.ModuleId, [WorkspaceModule.ModuleId], () => LocalDesignerModule.Create(databasePath, hosted)),
        new(BacklogModule.ModuleId, [WorkspaceModule.ModuleId], () => LocalBacklogModule.Create(databasePath, LocalDesignerModule.AddCatalogue, hosted))
    ]);
}

using Epic.Mcp;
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

    internal static IReadOnlyList<ModuleRegistration> ForApp(string[] enabled, string? defaultModule) => Array.AsReadOnly<ModuleRegistration>(
    [
        new(WorkspaceModule.ModuleId, [], () => new WorkspaceModule(enabled, defaultModule)),
        new(IndexModule.ModuleId, [WorkspaceModule.ModuleId], () => new IndexModule()),
        new(WorkspaceCatalogModule.ModuleId, [WorkspaceModule.ModuleId], () => new WorkspaceCatalogModule()),
        new(ReviewsModule.ModuleId, [WorkspaceModule.ModuleId, WorkspaceCatalogModule.ModuleId], () => new ReviewsModule()),
        new(DesignerModule.ModuleId, [WorkspaceModule.ModuleId], () => new DesignerModule())
    ]);
}

/// <summary>
/// Defers construction until the complete selection has passed validation.
/// </summary>
/// <param name="Id">The module-owned identity constant.</param>
/// <param name="Requires">Earlier registrations that must be selected.</param>
/// <param name="Create">A constructor without I/O or resource ownership.</param>
public sealed record ModuleRegistration(string Id, IReadOnlyList<string> Requires, Func<IMcpModule> Create);

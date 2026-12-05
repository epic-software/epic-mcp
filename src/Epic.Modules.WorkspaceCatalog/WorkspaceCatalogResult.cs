using System.ComponentModel;

namespace Epic.Modules.WorkspaceCatalog;

/// <summary>
/// Declares what the catalog tool returns, so its output schema and its result are one contract.
/// </summary>
/// <param name="Workspaces">Every workspace of the installation with its registered repositories.</param>
internal sealed record WorkspaceCatalogResult(
    [property: Description("Every local workspace, each with its registered repositories.")] IReadOnlyList<CatalogWorkspace> Workspaces);

/// <summary>
/// Describes one workspace a caller can select as a destination.
/// </summary>
/// <param name="Id">Stable workspace identity.</param>
/// <param name="Code">Short code of the workspace.</param>
/// <param name="Name">Display name of the workspace.</param>
/// <param name="Repositories">Repositories registered in the workspace.</param>
internal sealed record CatalogWorkspace(
    [property: Description("Workspace ID. Pass it as workspaceId to tools that take one.")] Guid Id,
    [property: Description("Short code of the workspace.")] string Code,
    [property: Description("Display name of the workspace.")] string Name,
    [property: Description("Repositories registered in this workspace.")] IReadOnlyList<CatalogRepository> Repositories);

/// <summary>
/// Describes one repository registered in a workspace.
/// </summary>
/// <param name="Id">Stable repository identity.</param>
/// <param name="Name">Display name of the repository.</param>
/// <param name="ShortKey">Short key of the repository within its workspace; null when none is recorded.</param>
internal sealed record CatalogRepository(
    [property: Description("Repository ID. Pass it as repositoryId to tools that take one.")] Guid Id,
    [property: Description("Display name of the repository.")] string Name,
    [property: Description("Short key of the repository within its workspace, or null when it has none.")] string? ShortKey);

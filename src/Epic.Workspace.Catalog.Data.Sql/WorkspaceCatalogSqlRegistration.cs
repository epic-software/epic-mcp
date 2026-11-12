using Epic.Workspace.Contracts;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;

namespace Epic.Workspace.Catalog.Data.Sql;

/// <summary>
/// Makes catalog reads available independently of the selected MCP modules.
/// </summary>
public static class WorkspaceCatalogPersistence
{
    /// <summary>
    /// Shares the published port without registering Workspace application operations.
    /// </summary>
    /// <param name="services">The composition service collection.</param>
    /// <param name="databasePath">The existing shared SQLite database file.</param>
    /// <remarks>Uses TryAddSingleton, so an earlier catalog registration takes precedence. No database work runs during registration.</remarks>
    public static void AddWorkspaceCatalog(this IServiceCollection services, string databasePath) =>
        services.TryAddSingleton<IWorkspaceCatalogQueryService>(new SqliteWorkspaceCatalogQueryService(databasePath));
}

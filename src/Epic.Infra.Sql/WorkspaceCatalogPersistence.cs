using Epic.Labs.Workspace.Contracts;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;

namespace Epic.Infra.Sql;

/// <summary>
/// Makes catalog reads available independently of the selected MCP modules.
/// </summary>
public static class WorkspaceCatalogPersistence
{
    /// <summary>
    /// Shares the published port without registering Workspace application operations.
    /// </summary>
    public static void AddWorkspaceCatalog(this IServiceCollection services, string databasePath) =>
        services.TryAddSingleton<IWorkspaceCatalog>(new SqlWorkspaceCatalog(databasePath));
}

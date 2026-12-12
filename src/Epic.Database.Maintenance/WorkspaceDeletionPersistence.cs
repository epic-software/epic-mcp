using Epic.Infra.Sqlite;
using Epic.Workspace;
using Epic.Workspace.Contracts;
using Microsoft.Extensions.DependencyInjection;

namespace Epic.Database.Maintenance;

/// <summary>
/// Composes the cross-module purge separately from any module's persistence context.
/// </summary>
public static class WorkspaceDeletionPersistence
{
    /// <summary>
    /// Uses the catalog's database and host workspace limit for the deletion store.
    /// </summary>
    public static void AddWorkspaceDeletion(this IServiceCollection services, string path, WorkspaceAccess access)
    {
        string configured = EpicDatabase.ConfiguredPath(path);
        string database = EpicDatabase.ResolvePath(configured);
        services.AddSingleton<IWorkspaceActivity>(new FileWorkspaceActivity(database));
        services.AddSingleton<IWorkspaceDeletionStore>(provider => new SqliteWorkspaceDeletionStore(database, configured, access,
            provider.GetService<TimeProvider>() ?? TimeProvider.System, provider.GetRequiredService<IWorkspaceActivity>()));
    }
}

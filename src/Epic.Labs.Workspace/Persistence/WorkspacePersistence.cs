using Epic.Infra.Sql;
using Epic.Labs.Workspace.Definitions;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

namespace Epic.Labs.Workspace.Persistence;

/// <summary>
/// Binds module-owned ports without exposing its domain definitions to shared projects.
/// </summary>
internal static class WorkspacePersistence
{
    internal static void AddWorkspacePersistence(this IServiceCollection services, string path)
    {
        services.AddDbContextFactory<DefinitionDbContext>(options => EpicDatabase.Configure(options, path));
        services.AddSingleton<IDefinitionStore, DefinitionStore>();
        services.AddSingleton<IWorkspaceRegistrationStore>(new WorkspaceRegistrationAdapter(new WorkspaceRegistrationStore(path)));
        services.AddSingleton<IRepositoryFolders, RepositoryFolderBrowser>();
        services.AddSingleton<IRepositoryReviewStore>(new RepositoryReviewStore(path));
        services.AddSingleton<IRepositoryPullRequestSource, AdoPullRequestSource>();
        services.AddSingleton<IWorkItemReportSource, AdoWorkItemReportSource>();
        services.AddSingleton<ISettingsStore>(new SettingsStoreAdapter(new SettingsStore(path)));
    }
}

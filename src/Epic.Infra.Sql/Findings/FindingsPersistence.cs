using Epic.Application.Findings;
using Epic.Mcp;
using Microsoft.Extensions.DependencyInjection;

namespace Epic.Infra.Sql.Findings;

/// <summary>
/// Binds application and review ports to the SQLite adapters.
/// </summary>
public static class FindingsPersistence
{
    /// <summary>
    /// Supplies short-lived contexts for each operation against the selected file.
    /// </summary>
    public static void AddFindingsPersistence(this IServiceCollection services, string databasePath)
    {
        services.AddDbContextFactory<EpicDbContext>(options => EpicDatabase.Configure(options, databasePath));
        services.AddSingleton<IFindingRepository, FindingSqlRepository>();
        services.AddSingleton<IWorkspaceReviewCatalog, WorkspaceReviewCatalog>();
        services.AddSingleton<IWorkspaceFlagReview, WorkspaceFlagReview>();
    }
}

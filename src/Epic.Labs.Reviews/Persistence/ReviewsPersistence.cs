using Epic.Labs.Reviews.Contracts;
using Epic.Infra.Sql;
using Epic.Infra.Sql.Findings;
using Epic.Labs.Reviews;
using Epic.Mcp;
using Microsoft.Extensions.DependencyInjection;

namespace Epic.Labs.Reviews.Persistence;

/// <summary>
/// Binds application and review ports to the SQLite adapters.
/// </summary>
public static class ReviewsPersistence
{
    /// <summary>
    /// Supplies short-lived contexts for each operation against the selected file.
    /// </summary>
    public static void AddReviewsPersistence(this IServiceCollection services, string databasePath)
    {
        services.AddEpicPersistence(databasePath);
        services.AddWorkspaceCatalog(databasePath);
        services.AddSingleton<RepositoryReviewStore>(new RepositoryReviewStore(databasePath));
        services.AddSingleton<IRepositoryReviewStore>(provider => provider.GetRequiredService<RepositoryReviewStore>());
        services.AddSingleton<FindingSqlRepository>();
        services.AddSingleton<IFindingRepository>(provider => provider.GetRequiredService<FindingSqlRepository>());
        services.AddSingleton<IFlagRegistrationStore>(provider => provider.GetRequiredService<FindingSqlRepository>());
        services.AddSingleton<IWorkspaceReviewCatalog, WorkspaceReviewCatalog>();
        services.AddSingleton<IWorkspaceFlagReview, WorkspaceFlagReview>();
    }
}

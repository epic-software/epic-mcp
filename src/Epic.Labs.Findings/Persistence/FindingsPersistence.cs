using Epic.Infra.Sql;
using Epic.Infra.Sql.Findings;
using Epic.Labs.Findings;
using Epic.Mcp;
using Microsoft.Extensions.DependencyInjection;

namespace Epic.Labs.Findings.Persistence;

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
        services.AddEpicPersistence(databasePath);
        services.AddSingleton<FindingSqlRepository>();
        services.AddSingleton<IFindingRepository>(provider => provider.GetRequiredService<FindingSqlRepository>());
        services.AddSingleton<IFlagRegistrationStore>(provider => provider.GetRequiredService<FindingSqlRepository>());
        services.AddSingleton<IWorkspaceReviewCatalog, WorkspaceReviewCatalog>();
        services.AddSingleton<IWorkspaceFlagReview, WorkspaceFlagReview>();
    }
}

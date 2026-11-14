using Epic.Reviews.Contracts;
using Epic.Reviews.Data.Sql;
using Microsoft.Extensions.DependencyInjection;

namespace Epic.Reviews.Composition;

/// <summary>
/// Shares application and persistence selection without importing transport or app assets.
/// </summary>
public static class ReviewsComposition
{
    /// <summary>
    /// Leaves provider and catalog policy with the caller while selecting real Reviews services.
    /// </summary>
    /// <param name="services">The runtime or scenario service collection.</param>
    /// <param name="databasePath">The absolute prepared SQLite file path.</param>
    public static void AddReviewsCore(this IServiceCollection services, string databasePath)
    {
        services.AddReviewsPersistence(databasePath);
        services.AddSingleton<FindingService>();
        services.AddSingleton<IFindingCommentService, FindingCommentService>();
        services.AddSingleton<IFlagDecisionService, FlagDecisionService>();
        services.AddSingleton<RepositoryPullRequests>();
        services.AddSingleton<PullRequestReviews>();
    }
}

using Epic.Reviews.Contracts;
using Epic.Reviews.Contracts.Findings;
using Epic.Reviews.Data.Sql;
using Epic.Reviews.Findings;
using Microsoft.Extensions.DependencyInjection;

namespace Epic.Reviews.Composition;

/// <summary>
/// Composes the Reviews use cases with their SQLite storage, without transport or app assets.
/// </summary>
public static class ReviewsComposition
{
    /// <summary>
    /// Registers every Reviews use case behind its interface, together with the SQLite adapters.
    /// </summary>
    /// <param name="services">The runtime or scenario service collection.</param>
    /// <param name="databasePath">The absolute prepared SQLite file path.</param>
    /// <exception cref="ArgumentNullException">The service collection is null.</exception>
    /// <remarks>
    /// The caller supplies the workspace catalog, Git origin reader, pull request and issue provider ports,
    /// and <see cref="Epic.Workspace.Contracts.IWorkspaceHostedCommitVerifier"/>. A local-only host can register
    /// <see cref="LocalOnlyHostedCommitVerifier"/> explicitly. The caller can also override the default <see cref="TimeProvider"/>.
    /// The catalog supplies repository assignments unless the caller registers a separate reader before calling this method.
    /// Both readers are limited by the catalog's workspace policy.
    /// </remarks>
    public static void AddReviewsCore(this IServiceCollection services, string databasePath)
    {
        ArgumentNullException.ThrowIfNull(services);
        services.AddReviewsPersistence(databasePath);
        services.AddSingleton<IFindingService, FindingService>();
        services.AddSingleton<IFlagRegistrationService, FlagRegistrationService>();
        services.AddSingleton<IFlagDecisionService, FlagDecisionService>();
        services.AddSingleton<IFindingCommentService, FindingCommentService>();
        services.AddSingleton<IFindingIssueService, FindingIssueService>();
        services.AddSingleton<IRepositoryPullRequestService, RepositoryPullRequests>();
        services.AddSingleton<IPullRequestReviewService, PullRequestReviews>();
    }
}

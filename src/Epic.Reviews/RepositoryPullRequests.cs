using Epic.Reviews.Contracts;
using Epic.Reviews.Contracts.Git;
using Epic.Reviews.Contracts.PullRequests;
using Epic.Workspace.Contracts;

namespace Epic.Reviews;

/// <summary>
/// Lists the active pull requests of the repositories registered in a workspace.
/// </summary>
public interface IRepositoryPullRequestService
{
    /// <summary>
    /// Reads the active pull requests of every registered checkout from its provider, without retaining anything.
    /// </summary>
    /// <param name="workspaceId">The selected workspace in the published catalog organization scope.</param>
    /// <param name="progress">Receives one report after each repository is read, successfully or not; null reports nothing.</param>
    /// <param name="cancellationToken">Forwarded to catalog, origin and provider reads.</param>
    /// <returns>
    /// One entry per registered checkout. A provider failure is reported in the entry of that repository and does
    /// not stop the others.
    /// </returns>
    /// <exception cref="OperationCanceledException">The caller cancelled.</exception>
    Task<RepositoryPullRequestCatalog[]> ListAsync(Guid workspaceId, IProgress<RepositoryCatalogProgress>? progress, CancellationToken cancellationToken);
}

/// <summary>
/// Tells how far a catalog read has come, so a caller can show progress while providers answer one by one.
/// </summary>
/// <param name="Completed">Repositories read so far, including the one just finished.</param>
/// <param name="Total">Repositories the catalog reads in all.</param>
/// <param name="RepositoryName">The name of the repository just finished.</param>
public sealed record RepositoryCatalogProgress(int Completed, int Total, string RepositoryName);

/// <summary>
/// Browses provider facts without retaining pull requests as local reviews.
/// </summary>
/// <param name="catalog">Resolves the repositories of a workspace.</param>
/// <param name="origins">Reads the Git origin of a checkout.</param>
/// <param name="pullRequests">Reads pull requests from the provider of that origin.</param>
public sealed class RepositoryPullRequests(IWorkspaceRepositoryAssignments catalog, IGitOriginQueryService origins, IPullRequestQueryService pullRequests)
    : IRepositoryPullRequestService
{
    /// <inheritdoc />
    public async Task<RepositoryPullRequestCatalog[]> ListAsync(Guid workspaceId, IProgress<RepositoryCatalogProgress>? progress,
        CancellationToken cancellationToken)
    {
        RepositoryCheckout[] checkouts = [.. catalog.ListReviewCheckouts(workspaceId, WorkspaceCatalogScope.OrganizationId, cancellationToken)];
        var result = new List<RepositoryPullRequestCatalog>(checkouts.Length);
        foreach (RepositoryCheckout checkout in checkouts)
        {
            try
            {
                string origin = await origins.GetOriginAsync(checkout.CheckoutPath, cancellationToken);
                IReadOnlyList<PullRequestPreviewDto> previews = await pullRequests.ListActiveAsync(origin, cancellationToken);
                PullRequestSummary[] summaries = previews
                    .Select(preview => PullRequestMapping.ToSummary(preview.Observation, preview.Description, isLocal: false))
                    .ToArray();
                result.Add(Entry(checkout, summaries, loadError: null));
            }
            catch (PullRequestAccessException error)
            {
                result.Add(Entry(checkout, [], error.Message));
            }

            progress?.Report(new RepositoryCatalogProgress(result.Count, checkouts.Length, checkout.RepositoryName));
        }

        return result.ToArray();
    }

    private static RepositoryPullRequestCatalog Entry(RepositoryCheckout checkout, PullRequestSummary[] summaries, string? loadError) => new(
        WorkspaceName: checkout.WorkspaceName,
        RepositoryName: checkout.RepositoryName,
        ShortName: checkout.ShortName,
        CheckoutPath: checkout.CheckoutPath,
        RepositoryId: checkout.RepositoryId,
        PullRequests: summaries,
        LoadError: loadError);
}

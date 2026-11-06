using Epic.Domain.Reviews.PullRequest;

namespace Epic.Labs.Workspace;

/// <summary>
/// Keeps external browsing separate from retaining a selected review.
/// </summary>
internal sealed class RepositoryPullRequests(IRepositoryReviewStore store, IRepositoryPullRequestSource source)
{
    /// <summary>Reads provider metadata without admitting it to local storage.</summary>
    internal async Task<RepositoryPullRequestCatalog[]> ListAsync(CancellationToken cancellationToken)
    {
        var result = new List<RepositoryPullRequestCatalog>();
        foreach (var checkout in await store.ListAsync(cancellationToken))
        {
            try { result.Add(Project(checkout, await source.ListAsync(checkout.CheckoutPath, cancellationToken), null)); }
            catch (PullRequestAccessException error) { result.Add(Project(checkout, [], error.Message)); }
        }
        return result.ToArray();
    }

    /// <summary>Rechecks the provider before retaining only the request chosen for review.</summary>
    internal async Task<RepositoryPullRequestSummary> ReviewAsync(string repositoryId, int number, CancellationToken cancellationToken)
    {
        if (number <= 0) throw new PullRequestAccessException("Choose a valid pull request number.");
        var checkout = (await store.ListAsync(cancellationToken)).SingleOrDefault(x => x.RepositoryId == repositoryId)
            ?? throw new PullRequestAccessException("The repository is not registered in this workspace.");
        var pull = await source.ReadAsync(checkout.CheckoutPath, number, cancellationToken);
        if (pull.Number != number) throw new PullRequestAccessException("Azure DevOps returned a different pull request.");
        await store.RetainAsync(repositoryId, pull, cancellationToken);
        return Summary(pull, true);
    }

    /// <summary>Requires a local review before reading its provider detail.</summary>
    internal async Task<RepositoryPullRequestDetail> DetailAsync(string repositoryId, int number, CancellationToken cancellationToken)
    {
        var checkout = (await store.ListAsync(cancellationToken)).SingleOrDefault(x => x.RepositoryId == repositoryId)
            ?? throw new PullRequestAccessException("The repository is not registered in this workspace.");
        if (!checkout.LocalNumbers.Contains(number))
            throw new PullRequestAccessException("Choose Review on the repository page before opening this pull request.");
        var details = await source.ReadDetailAsync(checkout.CheckoutPath, number, cancellationToken);
        if (details.Summary.Number != number) throw new PullRequestAccessException("Azure DevOps returned a different pull request.");
        return new(repositoryId, checkout.RepositoryName, details);
    }

    private static RepositoryPullRequestCatalog Project(RepositoryReviewCheckout checkout, IReadOnlyList<PullRequest> pulls, string? error) =>
        new(checkout.WorkspaceName, checkout.RepositoryName, checkout.ShortName, checkout.CheckoutPath, checkout.RepositoryId,
            pulls.Select(pull => Summary(pull, checkout.LocalNumbers.Contains(pull.Number ?? 0))).ToArray(), error);

    private static RepositoryPullRequestSummary Summary(PullRequest pull, bool isLocal) =>
        new(pull.Number, pull.ExternalReference, pull.Title, pull.Status, pull.IsDraft, pull.WebUrl?.AbsoluteUri, pull.ObservedAtUtc, isLocal);
}

/// <summary>Keeps the review use case independent of its storage provider.</summary>
internal interface IRepositoryReviewStore
{
    /// <summary>Reads membership and numbers already selected for review.</summary>
    Task<RepositoryReviewCheckout[]> ListAsync(CancellationToken cancellationToken);
    /// <summary>Commits one observation under its registered repository.</summary>
    Task RetainAsync(string repositoryId, PullRequest pull, CancellationToken cancellationToken);
}

/// <summary>Keeps provider access outside the review use case.</summary>
internal interface IRepositoryPullRequestSource
{
    /// <summary>Browses external metadata without a local write.</summary>
    Task<IReadOnlyList<PullRequest>> ListAsync(string? checkoutPath, CancellationToken cancellationToken);
    /// <summary>Observes one selected request before local admission.</summary>
    Task<PullRequest> ReadAsync(string? checkoutPath, int number, CancellationToken cancellationToken);
    /// <summary>Reads the evidence shown for a selected local review.</summary>
    Task<PullRequestReviewDetails> ReadDetailAsync(string? checkoutPath, int number, CancellationToken cancellationToken);
}

/// <summary>Scopes external reads and local membership to a registered checkout.</summary>
internal sealed record RepositoryReviewCheckout(string WorkspaceName, string RepositoryName, string? ShortName,
    string? CheckoutPath, string RepositoryId, long[] LocalNumbers);

/// <summary>Keeps unavailable lists distinct from empty repositories.</summary>
internal sealed record RepositoryPullRequestCatalog(string WorkspaceName, string RepositoryName, string? ShortName,
    string? CheckoutPath, string RepositoryId, RepositoryPullRequestSummary[] PullRequests, string? LoadError);

/// <summary>Projects external metadata and local membership without Finding data.</summary>
internal sealed record RepositoryPullRequestSummary(long? Number, string? ExternalReference, string? Title, string? Status,
    bool? IsDraft, string? WebUrl, DateTimeOffset ObservedAtUtc, bool IsLocal);

/// <summary>Reports access failures without exposing provider credentials.</summary>
internal sealed class PullRequestAccessException(string message) : Exception(message);

using System.Globalization;
using Epic.Connectors.GitHub.PullRequests.Dtos;
using Epic.Connectors.GitHub.Transport;
using Epic.Reviews.Contracts.PullRequests;

namespace Epic.Connectors.GitHub.PullRequests;

/// <summary>
/// Translates GitHub observations into the read contract owned by Reviews.
/// </summary>
public sealed class GitHubPullRequestQueryService : IPullRequestQueryService
{
    private const string NumberReferencePrefix = "number:";

    private readonly GitHubApiConnection _connection;
    private readonly PullRequestEvidenceReader _evidenceReader;

    /// <summary>
    /// Borrows the host-owned HTTP client, which must disable automatic redirects.
    /// </summary>
    public GitHubPullRequestQueryService(HttpClient httpClient, Func<string?> readToken)
        : this(new GitHubApiConnection(
            httpClient ?? throw new ArgumentNullException(nameof(httpClient)),
            readToken ?? throw new ArgumentNullException(nameof(readToken))))
    {
    }

    /// <summary>
    /// Shares transport policy with the connector's other operations.
    /// </summary>
    internal GitHubPullRequestQueryService(GitHubApiConnection connection)
    {
        ArgumentNullException.ThrowIfNull(connection);

        _connection = connection;
        _evidenceReader = new PullRequestEvidenceReader(connection);
    }

    /// <inheritdoc />
    public async Task<IReadOnlyList<PullRequestPreviewDto>> ListActiveAsync(
        string origin,
        CancellationToken cancellationToken)
    {
        GitHubRepositoryAddress address = GetRepositoryAddress(origin, cancellationToken);
        IReadOnlyList<PullDto> pullRequests = await _connection.ListAsync<PullDto>(
            $"{address.ApiPath}/pulls?state=open&sort=created&direction=desc",
            cancellationToken, readRepositoryId: pull => pull.Base.Repo?.Id).ConfigureAwait(false);
        var previews = new List<PullRequestPreviewDto>(pullRequests.Count);

        foreach (PullDto pullRequest in pullRequests
            .OrderByDescending(pullRequest => pullRequest.CreatedAt)
            .ThenByDescending(pullRequest => pullRequest.Number))
        {
            PullRequestMapping.Validate(pullRequest);
            IReadOnlyList<ReviewDto> reviews = await ReadReviewsAsync(
                address, pullRequest.Number, pullRequest.Base.Repo!.Id, cancellationToken).ConfigureAwait(false);

            previews.Add(PullRequestMapping.Preview(pullRequest, reviews, DateTimeOffset.UtcNow));
        }

        return previews;
    }

    /// <inheritdoc />
    public async Task<PullRequestPreviewDto> GetAsync(
        string origin,
        PullRequestLocatorDto identity,
        CancellationToken cancellationToken)
    {
        GitHubRepositoryAddress address = GetRepositoryAddress(origin, cancellationToken);
        PullDto pullRequest = await ReadAsync(address, identity, cancellationToken).ConfigureAwait(false);
        IReadOnlyList<ReviewDto> reviews = await ReadReviewsAsync(
            address, pullRequest.Number, pullRequest.Base.Repo!.Id, cancellationToken).ConfigureAwait(false);

        return PullRequestMapping.Preview(pullRequest, reviews, DateTimeOffset.UtcNow);
    }

    /// <inheritdoc />
    public async Task<(PullRequestSnapshotDto Observation, PullRequestEvidenceDto Evidence)> GetDetailsAsync(
        string origin,
        PullRequestLocatorDto identity,
        CancellationToken cancellationToken)
    {
        GitHubRepositoryAddress address = GetRepositoryAddress(origin, cancellationToken);
        PullDto initial = await ReadAsync(address, identity, cancellationToken).ConfigureAwait(false);
        PullRequestEvidenceDto evidence = await _evidenceReader.ReadAsync(
            address, initial, cancellationToken).ConfigureAwait(false);
        PullDto current = await ReadAsync(address, identity, cancellationToken).ConfigureAwait(false);

        ValidateUnchangedRevision(initial, current);

        PullRequestSnapshotDto observation = PullRequestMapping.Preview(
            current, [], DateTimeOffset.UtcNow).Observation;

        return (observation, evidence);
    }

    /// <summary>
    /// Validates selected identity before comment operations can use provider data.
    /// </summary>
    internal Task<PullDto> ReadAsync(
        string origin,
        PullRequestLocatorDto identity,
        CancellationToken cancellationToken)
    {
        GitHubRepositoryAddress address = GetRepositoryAddress(origin, cancellationToken);
        return ReadAsync(address, identity, cancellationToken);
    }

    /// <summary>
    /// Rejects unsupported origins before any credential lookup or provider request.
    /// </summary>
    internal static GitHubRepositoryAddress GetRepositoryAddress(string origin, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();

        return GitHubRepositoryAddress.Parse(origin)
            ?? throw new PullRequestAccessException(
                "This checkout needs a GitHub origin remote.",
                PullRequestFailureKind.Validation);
    }

    private async Task<PullDto> ReadAsync(
        GitHubRepositoryAddress address,
        PullRequestLocatorDto identity,
        CancellationToken cancellationToken)
    {
        int number = ValidateIdentity(address, identity);
        string path = $"{address.ApiPath}/pulls/{number.ToString(CultureInfo.InvariantCulture)}";
        PullDto pullRequest = await _connection.GetAsync<PullDto>(path, cancellationToken).ConfigureAwait(false);

        PullRequestMapping.Validate(pullRequest);

        PullRequestLocatorDto observedIdentity = PullRequestMapping.Preview(
            pullRequest, [], DateTimeOffset.UtcNow).Observation.Identity;

        if (observedIdentity != identity)
        {
            throw new PullRequestAccessException(
                "GitHub returned a different pull request or repository.",
                PullRequestFailureKind.IdentityMismatch);
        }

        return pullRequest;
    }

    private Task<IReadOnlyList<ReviewDto>> ReadReviewsAsync(
        GitHubRepositoryAddress address,
        int number,
        long repositoryId,
        CancellationToken cancellationToken)
    {
        string path = $"{address.ApiPath}/pulls/{number.ToString(CultureInfo.InvariantCulture)}/reviews";
        return _connection.ListAsync<ReviewDto>(path, cancellationToken, repositoryId);
    }

    private static int ValidateIdentity(GitHubRepositoryAddress address, PullRequestLocatorDto identity)
    {
        if (identity?.Repository?.Provider != "github"
            || identity.Reference is not { } reference
            || !reference.StartsWith(NumberReferencePrefix, StringComparison.Ordinal)
            || !int.TryParse(
                reference.AsSpan(NumberReferencePrefix.Length),
                NumberStyles.None,
                CultureInfo.InvariantCulture,
                out int number)
            || number <= 0
            || identity.Repository.Organization != $"https://github.com/{address.Owner.ToLowerInvariant()}"
            || !long.TryParse(
                identity.Repository.NativeRepositoryId,
                NumberStyles.None,
                CultureInfo.InvariantCulture,
                out long repositoryId)
            || repositoryId <= 0)
        {
            throw new PullRequestAccessException(
                "Choose a valid GitHub pull request.",
                PullRequestFailureKind.Validation);
        }

        return number;
    }

    private static void ValidateUnchangedRevision(PullDto initial, PullDto current)
    {
        if (initial.Head.Sha != current.Head.Sha
            || initial.Base.Sha != current.Base.Sha
            || initial.Base.Ref != current.Base.Ref
            || initial.Commits != current.Commits
            || initial.ChangedFiles != current.ChangedFiles)
        {
            throw new PullRequestAccessException(
                "The GitHub pull request changed during retrieval. Reload its evidence.",
                PullRequestFailureKind.StaleRevision);
        }
    }
}

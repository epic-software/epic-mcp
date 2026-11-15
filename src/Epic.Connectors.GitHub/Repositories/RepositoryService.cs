using System.Globalization;
using Epic.Connectors.GitHub.Repositories.Dtos;
using Epic.Connectors.GitHub.Transport;
using Epic.Connectors.GitHub.Transport.GraphQl;
using Epic.Reviews.Contracts.PullRequests;
using Epic.Reviews.Contracts.Repositories;

namespace Epic.Connectors.GitHub.Repositories;

/// <summary>
/// Preserves authenticated discovery, including private and empty repositories.
/// </summary>
internal sealed class RepositoryService : IRepositoryService
{
    private const string Query = """
        query Repositories($owner: String!, $cursor: String) {
          repositoryOwner(login: $owner) { repositories(first: 100, after: $cursor, ownerAffiliations: OWNER) {
            nodes { fullDatabaseId name defaultBranchRef { name } url }
            pageInfo { hasNextPage endCursor }
          } }
        }
        """;

    private readonly GitHubGraphQlClient _graphQl;

    /// <summary>
    /// Shares the GraphQL client of the connector.
    /// </summary>
    internal RepositoryService(GitHubGraphQlClient graphQl)
    {
        ArgumentNullException.ThrowIfNull(graphQl);

        _graphQl = graphQl;
    }

    /// <inheritdoc />
    public async Task<IReadOnlyList<RepositoryInfoDto>> ListAsync(string scope, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        if (!GitHubRepositoryAddress.ValidSegment(scope))
        {
            throw new ArgumentException("Choose a valid GitHub account.", nameof(scope));
        }

        var result = new List<RepositoryInfoDto>();
        var cursors = new GraphQlPager();
        string? cursor = null;
        do
        {
            RepositoryDataDto data = await _graphQl.QueryAsync(
                Query, new RepositoryVariables(scope, cursor),
                GitHubGraphQlJsonContext.Default.RepositoriesRequest, GitHubGraphQlJsonContext.Default.RepositoriesResponse,
                cancellationToken).ConfigureAwait(false);
            PageDto<DiscoveredRepositoryDto> page = data.RepositoryOwner?.Repositories ?? throw new PullRequestAccessException("The GitHub account is not available to this token.");
            foreach (DiscoveredRepositoryDto repository in page.Nodes)
            {
                if (repository.FullDatabaseId <= 0 || string.IsNullOrWhiteSpace(repository.Name) || !repository.Url.IsAbsoluteUri ||
                    repository.Url.Scheme != Uri.UriSchemeHttps || repository.Url.Host != GitHubRepositoryAddress.Host)
                {
                    throw GitHubFailure.InvalidResponse();
                }

                result.Add(new(repository.FullDatabaseId.ToString(CultureInfo.InvariantCulture), repository.Name,
                    repository.DefaultBranchRef?.Name, repository.Url));
            }
            cursor = cursors.Next(page.PageInfo);
        } while (cursor is not null);
        return result;
    }
}

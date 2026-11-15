using Epic.Connectors.GitHub.PullRequests.Dtos;
using Epic.Connectors.GitHub.Repositories.Dtos;
using Epic.Connectors.GitHub.Transport;
using Epic.Reviews.Contracts.PullRequests;
using Epic.Reviews.Contracts.Repositories;

namespace Epic.Connectors.GitHub.Repositories;

/// <summary>
/// Preserves authenticated discovery, including private and empty repositories.
/// </summary>
public sealed class RepositoryService : IRepositoryService
{
    private readonly GitHubApiConnection _connection;
    private const string Query = """
        query Repositories($owner: String!, $cursor: String) {
          repositoryOwner(login: $owner) { repositories(first: 100, after: $cursor, ownerAffiliations: OWNER) {
            nodes { fullDatabaseId name defaultBranchRef { name } url }
            pageInfo { hasNextPage endCursor }
          } }
        }
        """;

    /// <summary>
    /// Reuses the host-owned HTTP client, which must disable automatic redirects.
    /// </summary>
    public RepositoryService(HttpClient httpClient, Func<string?> readToken) : this(new GitHubApiConnection(httpClient, readToken)) { }

    /// <summary>
    /// Lets provider fixtures reuse the concrete transport without adding a public connection abstraction.
    /// </summary>
    internal RepositoryService(GitHubApiConnection connection) => _connection = connection;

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
            RepositoryDataDto data = await _connection.QueryAsync<RepositoryDataDto, RepositoryVariables>(Query, new(scope, cursor), cancellationToken);
            PageDto<DiscoveredRepositoryDto> page = data.RepositoryOwner?.Repositories ?? throw new PullRequestAccessException("The GitHub account is not available to this token.");
            foreach (DiscoveredRepositoryDto repository in page.Nodes)
            {
                if (repository.FullDatabaseId <= 0 || string.IsNullOrWhiteSpace(repository.Name) || !repository.Url.IsAbsoluteUri ||
                    repository.Url.Scheme != Uri.UriSchemeHttps || repository.Url.Host != "github.com")
                {
                    throw GitHubApiConnection.InvalidResponse();
                }

                result.Add(new(repository.FullDatabaseId.ToString(System.Globalization.CultureInfo.InvariantCulture), repository.Name,
                    repository.DefaultBranchRef?.Name, repository.Url));
            }
            cursor = cursors.Next(page.PageInfo);
        } while (cursor is not null);
        return result;
    }
}

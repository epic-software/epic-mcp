using System.Globalization;
using Epic.Connectors.GitHub.Repositories.Dtos;
using Epic.Connectors.GitHub.Transport;
using Epic.Connectors.GitHub.Transport.GraphQl;
using Epic.Reviews.Contracts.PullRequests;
using Epic.Reviews.Contracts.Repositories;
using Epic.Workspace.Contracts;

namespace Epic.Connectors.GitHub.Repositories;

/// <summary>
/// Preserves authenticated discovery, including private and empty repositories.
/// </summary>
internal sealed class GitHubRepositoryService : IRepositoryService
{
    private readonly GitHubGraphQlClient _graphQl;

    /// <summary>
    /// Shares the GraphQL client of the connector.
    /// </summary>
    internal GitHubRepositoryService(GitHubGraphQlClient graphQl)
    {
        ArgumentNullException.ThrowIfNull(graphQl);

        _graphQl = graphQl;
    }

    /// <summary>
    /// Lists the account's visible repositories only when every discovery page is usable.
    /// </summary>
    /// <inheritdoc />
    public Task<IReadOnlyList<RepositoryInfoDto>> ListAsync(
        string scope,
        CancellationToken cancellationToken) => _graphQl.RunAsync<IReadOnlyList<RepositoryInfoDto>>(async () =>
    {
        cancellationToken.ThrowIfCancellationRequested();
        if (!GitHubRepositoryAddress.IsValidSegment(scope))
        {
            throw new ArgumentException("Choose a valid GitHub account.", nameof(scope));
        }

        var result = new List<RepositoryInfoDto>();
        var cursors = new GraphQlPager();
        string? cursor = null;
        do
        {
            RepositoryDataDto data = await _graphQl.QueryAsync(
                new(GitHubRepositoryAddress.GetAccountCredentialOrigin(scope), ProviderAccessKind.Discover),
                RepositoryQueries.OwnedRepositories, new RepositoryVariables(scope, cursor),
                GitHubGraphQlJsonContext.Default.RepositoriesRequest, GitHubGraphQlJsonContext.Default.RepositoriesResponse,
                cancellationToken).ConfigureAwait(false);
            PageDto<DiscoveredRepositoryDto> page = data.RepositoryOwner?.Repositories
                ?? throw new PullRequestAccessException("The GitHub account is not available to this token.");
            foreach (DiscoveredRepositoryDto repository in page.ReadNodes())
            {
                if (repository.FullDatabaseId <= 0 || string.IsNullOrWhiteSpace(repository.Name) || !repository.Url.IsAbsoluteUri ||
                    repository.Url.Scheme != Uri.UriSchemeHttps || repository.Url.Host != GitHubRepositoryAddress.Host)
                {
                    throw GitHubFailure.InvalidResponse();
                }

                result.Add(new RepositoryInfoDto(
                    Id: repository.FullDatabaseId.ToString(CultureInfo.InvariantCulture),
                    Name: repository.Name,
                    DefaultBranch: repository.DefaultBranchRef?.Name,
                    WebUrl: repository.Url));
            }
            cursor = cursors.Advance(page.PageInfo);
        } while (cursor is not null);
        return result;
    }, cancellationToken);
}

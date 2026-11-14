using System.Text.Json;
using Epic.Connectors.GitHub.Repositories;
using Epic.Reviews.Contracts.PullRequests;
using Epic.Reviews.Contracts.Repositories;
using Xunit;

namespace Epic.Connectors.Tests;

/// <summary>
/// Pins GitHub repository discovery for one account.
/// </summary>
[Trait("Requirement", "github-repositories")]
public sealed class GitHubRepositoryTests
{
    /// <summary>
    /// Rejects a malformed account name and a cancelled call before any request.
    /// </summary>
    [Fact]
    public async Task Repositories_RejectsMalformedAccountNamesBeforeCredentials()
    {
        using var api = new GitHubTestApi();
        using GitHubTestConnection connection = api.Connect(() => throw new InvalidOperationException("Credentials must remain unread."));
        var service = new RepositoryService(connection.Http, connection.ReadToken);
        await Assert.ThrowsAsync<ArgumentException>(() => service.ListAsync("team/../other", CancellationToken.None));
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => service.ListAsync("team", new CancellationToken(true)));
        Assert.Empty(api.Requests);
    }

    /// <summary>
    /// Follows the GraphQL cursor across pages, keeps a repository without a default branch and keeps ids
    /// beyond the 32-bit range as text.
    /// </summary>
    [Fact]
    public async Task Repositories_PaginatesVisibleRepositoriesAndRetainsEmptyRepositoryMetadata()
    {
        using var api = new GitHubTestApi
        {
            Respond = (_, body) =>
        {
            Assert.Contains("ownerAffiliations: OWNER", body.GetProperty("query").GetString());
            JsonElement variables = body.GetProperty("variables");
            Assert.Equal("team", variables.GetProperty("owner").GetString());
            var first = variables.GetProperty("cursor").ValueKind == JsonValueKind.Null;
            return new
            {
                data = new
                {
                    repositoryOwner = new
                    {
                        repositories = new
                        {
                            nodes = new[] { new { fullDatabaseId = first ? "123" : "2147483648", name = first ? "private" : "empty", defaultBranchRef = first ? new { name = "main" } : null, url = "https://github.com/team/repo" } },
                            pageInfo = new { hasNextPage = first, endCursor = "page-1" }
                        }
                    }
                }
            };
        }
        };
        using GitHubTestConnection connection = api.Connect();
        IReadOnlyList<RepositoryInfoDto> result = await new RepositoryService(connection.Http, connection.ReadToken).ListAsync("team", CancellationToken.None);
        Assert.Equal(2, result.Count);
        Assert.Equal("main", result[0].DefaultBranch);
        Assert.Null(result[1].DefaultBranch);
        Assert.Equal("2147483648", result[1].Id);
        Assert.Equal(2, api.Requests.Count);
    }

    /// <summary>
    /// Fails on an unknown account, and on a page that announces more with a cursor that does not advance.
    /// </summary>
    [Fact]
    public async Task Repositories_RejectsMissingAccountsAndBrokenPagination()
    {
        using var api = new GitHubTestApi { Respond = (_, _) => new { data = new { repositoryOwner = (object?)null } } };
        using GitHubTestConnection connection = api.Connect();
        var service = new RepositoryService(connection.Http, connection.ReadToken);
        await Assert.ThrowsAsync<PullRequestAccessException>(() => service.ListAsync("missing", CancellationToken.None));
        api.Respond = (_, _) => new
        {
            data = new
            {
                repositoryOwner = new
                {
                    repositories = new
                    {
                        nodes = Array.Empty<object>(),
                        pageInfo = new { hasNextPage = true, endCursor = "repeat" }
                    }
                }
            }
        };
        await Assert.ThrowsAsync<PullRequestAccessException>(() => service.ListAsync("team", CancellationToken.None));
        Assert.Equal(3, api.Requests.Count);
    }
}

using System.Text.Json;
using Epic.Reviews.Contracts.PullRequests;
using Epic.Reviews.Contracts.Repositories;

namespace Epic.Connectors.Tests;

/// <summary>
/// Pins GitHub repository discovery for one account.
/// </summary>
[Property("Requirement", "github-repositories")]
public sealed class GitHubRepositoryTests : IDisposable
{
    private readonly GitHubTestApi _api = new();
    private GitHubTestConnection Sut => _api.Connect();
    public void Dispose() => _api.Dispose();

    /// <summary>
    /// Rejects a malformed account name and a cancelled call before any request.
    /// </summary>
    [Test]
    public async Task Repositories_RejectsMalformedAccountNamesBeforeCredentials()
    {
        // Arrange
        using GitHubTestConnection connection = _api.Connect(() => throw new InvalidOperationException("Credentials must remain unread."));
        IRepositoryService service = connection.Repositories;

        // Act
        Func<Task> act = () => service.ListAsync("team/../other", CancellationToken.None);

        // Assert
        await Assert.That(act).ThrowsExactly<ArgumentException>();
        await Assert.That(() => service.ListAsync("team", new CancellationToken(true))).Throws<OperationCanceledException>();
        await Assert.That(_api.Requests).IsEmpty();
    }

    /// <summary>
    /// Follows the GraphQL cursor across pages, keeps a repository without a default branch and keeps ids
    /// beyond the 32-bit range as text.
    /// </summary>
    [Test]
    public async Task Repositories_PaginatesVisibleRepositoriesAndRetainsEmptyRepositoryMetadata()
    {
        // Arrange
        _api.Respond = (_, body) =>
        {
            JsonElement variables = body.GetProperty("variables");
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
        };
        using GitHubTestConnection connection = Sut;

        // Act
        IReadOnlyList<RepositoryInfoDto> result = await connection.Repositories.ListAsync("team", CancellationToken.None);

        // Assert
        await Assert.That(_api.Requests).All(request => request.Body.GetProperty("variables").GetProperty("owner").GetString() == "team");
        await Assert.That(_api.Requests.First().Body.GetProperty("query").GetString()).Contains("ownerAffiliations: OWNER");
        await Assert.That(result.Count).IsEqualTo(2);
        await Assert.That(result[0].DefaultBranch).IsEqualTo("main");
        await Assert.That(result[1].DefaultBranch).IsNull();
        await Assert.That(result[1].Id).IsEqualTo("2147483648");
        await Assert.That(_api.Requests.Count).IsEqualTo(2);
    }

    /// <summary>
    /// Fails on an unknown account, and on a page that announces more with a cursor that does not advance.
    /// </summary>
    [Test]
    public async Task Repositories_RejectsMissingAccountsAndBrokenPagination()
    {
        // Arrange
        _api.Respond = (_, _) => new { data = new { repositoryOwner = (object?)null } };
        using GitHubTestConnection connection = Sut;
        IRepositoryService service = connection.Repositories;

        // Act
        Func<Task> act = () => service.ListAsync("missing", CancellationToken.None);

        // Assert
        await Assert.That(act).ThrowsExactly<PullRequestAccessException>();
        _api.Respond = (_, _) => new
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
        await Assert.That(() => service.ListAsync("team", CancellationToken.None)).ThrowsExactly<PullRequestAccessException>();
        await Assert.That(_api.Requests.Count).IsEqualTo(3);
        _api.Respond = (_, _) => new
        {
            data = new
            {
                repositoryOwner = new
                {
                    repositories = new
                    {
                        nodes = new object?[] { null },
                        pageInfo = new { hasNextPage = false }
                    }
                }
            }
        };
        PullRequestAccessException invalid = (await Assert.That(() => service.ListAsync("team", CancellationToken.None))
            .ThrowsExactly<PullRequestAccessException>())!;
        await Assert.That(invalid.Kind).IsEqualTo(PullRequestFailureKind.InvalidResponse);
    }
}

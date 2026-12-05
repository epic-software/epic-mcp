using System.Text.Json;
using Epic.Reviews.Contracts.PullRequests;
using Epic.Reviews.Contracts.Repositories;

namespace Epic.Connectors.Tests;

/// <summary>
/// Pins GitHub repository discovery for one account through a controlled GraphQL transport.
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
    /// Reports an account absent from the provider response without attempting another page.
    /// </summary>
    [Test]
    public async Task Repositories_MissingAccount_StopsAfterFirstRequest()
    {
        _api.Respond = (_, _) => new { data = new { repositoryOwner = (object?)null } };
        using GitHubTestConnection connection = Sut;

        Func<Task> act = () => connection.Repositories.ListAsync("missing", CancellationToken.None);

        PullRequestAccessException failure = (await Assert.That(act).ThrowsExactly<PullRequestAccessException>())!;
        await Assert.That(failure.Kind).IsEqualTo(PullRequestFailureKind.Unavailable);
        await Assert.That(_api.Requests).HasSingleItem();
    }

    /// <summary>
    /// Reports an incomplete catalog when the provider repeats a continuation.
    /// </summary>
    [Test]
    public async Task Repositories_RepeatedCursor_ReportsIncompleteDetail()
    {
        using GitHubTestConnection connection = Sut;
        _api.Respond = (_, _) => RepositoryPage([], hasNextPage: true, endCursor: "repeat");

        Func<Task> act = () => connection.Repositories.ListAsync("team", CancellationToken.None);

        PullRequestAccessException invalid = (await Assert.That(act).ThrowsExactly<PullRequestAccessException>())!;
        await Assert.That(invalid.Kind).IsEqualTo(PullRequestFailureKind.IncompleteDetail);
        await Assert.That(_api.Requests.Select(request => request.Body.GetProperty("variables").GetProperty("cursor").GetString()).ToArray())
            .IsEquivalentTo(new string?[] { null, "repeat" }, CollectionOrdering.Matching);
    }

    /// <summary>
    /// Rejects a nullable GraphQL node as incomplete provider data instead of exposing it as a repository.
    /// </summary>
    [Test]
    public async Task Repositories_NullNode_ReportsInvalidResponse()
    {
        _api.Respond = (_, _) => RepositoryPage([null], hasNextPage: false, endCursor: null);
        using GitHubTestConnection connection = Sut;

        Func<Task> act = () => connection.Repositories.ListAsync("team", CancellationToken.None);

        PullRequestAccessException invalid = (await Assert.That(act).ThrowsExactly<PullRequestAccessException>())!;
        await Assert.That(invalid.Kind).IsEqualTo(PullRequestFailureKind.InvalidResponse);
        (HttpMethod Method, string Path, JsonElement Body) request = await Assert.That(_api.Requests).HasSingleItem();
        await Assert.That(request.Body.GetProperty("variables").GetProperty("owner").GetString()).IsEqualTo("team");
    }

    private static object RepositoryPage(object?[] nodes, bool hasNextPage, string? endCursor) =>
        new { data = new { repositoryOwner = new { repositories = new { nodes, pageInfo = new { hasNextPage, endCursor } } } } };
}

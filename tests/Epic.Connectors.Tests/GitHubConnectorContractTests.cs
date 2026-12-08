using System.Net;
using System.Text.Json;
using System.Text.Json.Nodes;
using Epic.Reviews.Contracts.Comments;
using Epic.Reviews.Contracts.PullRequests;

namespace Epic.Connectors.Tests;

/// <summary>
/// Holds the GitHub connector to the promises every pull request connector keeps.
/// </summary>
[Property("Requirement", "github-pull-requests")]
[InheritsTests]
public sealed class GitHubConnectorContractTests : PullRequestConnectorContract
{
    internal override ConnectorHarness Sut => new GitHubConnectorHarness();
}

/// <summary>
/// Serves pull request 42 and general comment 10 from the in-memory GitHub API.
/// </summary>
internal sealed class GitHubConnectorHarness : ConnectorHarness
{
    private const string PullRequestPath = "/repos/team/repo/pulls/42";
    private const string CommentsPath = "/repos/team/repo/issues/42/comments";
    private const string CommentPath = "/repos/team/repo/issues/comments/10";

    private readonly GitHubTestApi _api = new();
    private readonly GitHubTestConnection _connection;
    private readonly Dictionary<string, Func<object?>> _answers = new(StringComparer.Ordinal);
    private string? _token = "test-secret";
    private int _credentialReads;

    internal GitHubConnectorHarness()
    {
        _api.Respond = Answer;
        _connection = _api.Connect(() =>
        {
            _credentialReads++;
            return _token;
        });
    }

    internal override IPullRequestQueryService Queries => _connection.PullRequests;

    internal override IPullRequestCommentService Comments => _connection.Comments;

    internal override string Origin => "https://github.com/team/repo";

    internal override string ForeignOrigin => AdoTestApi.Origin;

    internal override PullRequestLocatorDto Identity => GitHubTestApi.Identity();

    internal override PullRequestLocatorDto IdentityOfAnotherOrganization =>
        Identity with { Repository = Identity.Repository with { Organization = "https://github.com/other" } };

    internal override CommentReferenceDto Comment => new(Identity, CommentKind.General, "10", null);

    internal override int CredentialReads => _credentialReads;

    internal override int ProviderCalls => _api.Requests.Count;

    internal override int Writes => _api.Requests.Count(request => request.Method != HttpMethod.Get && request.Path != "/graphql");

    /// <summary>
    /// The connector links the caller's token to its own deadline, so the provider sees another token.
    /// </summary>
    internal override void Expect(CancellationToken cancellationToken)
    {
    }

    internal override void RemoveCredentials() => _token = null;

    internal override void AnswerWithAnotherRepository() => _answers[PullRequestPath] = () =>
    {
        JsonNode pullRequest = JsonSerializer.SerializeToNode(GitHubTestApi.Pull())!;
        pullRequest["base"]!["repo"]!["id"] = 999;
        return pullRequest;
    };

    internal override void RefuseReads(HttpStatusCode status) => _answers[PullRequestPath] = () => Refusal(status);

    internal override void RefuseWrites(HttpStatusCode status) => _answers[CommentsPath] = () => Refusal(status);

    internal override void LoseAnswersToWrites() =>
        _answers[CommentsPath] = () => throw new HttpRequestException(ProviderText);

    internal override void AnswerWritesWithAnUnusableReceipt() => _answers[CommentsPath] = () => new { id = 0 };

    internal override void CancelDuringRead(CancellationTokenSource cancellation) => _api.Hold = async (path, signal) =>
    {
        if (path == PullRequestPath)
        {
            await cancellation.CancelAsync();
            await Task.Delay(Timeout.InfiniteTimeSpan, signal);
        }
    };

    internal override void CancelDuringWrite(CancellationTokenSource cancellation) => _api.Hold = async (path, signal) =>
    {
        // The API records a request before it holds it, so the last one is the request that is held here.
        if (path != "/graphql" && _api.Requests.Last().Method != HttpMethod.Get)
        {
            await cancellation.CancelAsync();
            await Task.Delay(Timeout.InfiniteTimeSpan, signal);
        }
    };

    public override void Dispose()
    {
        _connection.Dispose();
        _api.Dispose();
    }

    private object? Answer(string path, JsonElement body)
    {
        if (_answers.TryGetValue(path, out Func<object?>? answer))
        {
            return answer();
        }

        if (path.StartsWith("/repos/team/repo/pulls?", StringComparison.Ordinal))
        {
            return new[] { GitHubTestApi.Pull() };
        }

        return path switch
        {
            CommentsPath or CommentPath => new { id = 10, issue_url = "https://api.github.com/repos/team/repo/issues/42" },
            _ => GitHubTestApi.Detail(path, body)
        };
    }

    private static HttpResponseMessage Refusal(HttpStatusCode status) => new(status)
    {
        Content = new StringContent(JsonSerializer.Serialize(new { message = ProviderText }))
    };
}

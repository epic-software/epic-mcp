using System.Net;
using System.Text.Json;
using Epic.Reviews.Contracts.Issues;
using Epic.Reviews.Contracts.PullRequests;
using Epic.Workspace.Contracts;
using Xunit;

namespace Epic.Connectors.Tests;

/// <summary>
/// Pins the GitHub issue write path: the repository and its readers are proven before a write, the issue is
/// sent once, and its receipt is checked before it is handed out.
/// </summary>
[Trait("Requirement", "github-issues")]
public sealed class GitHubIssueTests
{
    private const string Origin = "https://github.com/team/repo";
    private const string RepositoryPath = "/repos/team/repo";
    private const string IssuesPath = "/repos/team/repo/issues";
    private const string ProviderText = "provider-detail-that-must-stay-inside";

    private static readonly ProviderRepositoryDto s_repository = GitHubTestApi.Identity().Repository;
    private static readonly IssueDraftDto s_draft = new("Order handler dereferences null", "The handler reads `order.Id` before the null check.");

    /// <summary>
    /// Reads the repository, then posts one issue that carries the title and the text and nothing else. The
    /// reference names the repository the caller asked for, the number, the native id and the page of the issue.
    /// </summary>
    [Fact]
    public async Task Issues_OpenOneIssueWithExactlyTheApprovedTitleAndText()
    {
        using var api = new GitHubTestApi { Respond = Respond() };
        using GitHubTestConnection connection = api.Connect();

        IssueReferenceDto issue = await connection.Issues.CreateAsync(
            Origin, s_repository, RepositoryVisibility.Private, s_draft, CancellationToken.None);

        Assert.Equal(new IssueReferenceDto(s_repository, 7, "9001", new Uri("https://github.com/team/repo/issues/7")), issue);
        Assert.Equal(
            new[] { (HttpMethod.Get, RepositoryPath), (HttpMethod.Post, IssuesPath) },
            api.Requests.Select(request => (request.Method, request.Path)).ToArray());
        JsonElement body = api.Requests.Last().Body;
        Assert.Equal(new[] { "title", "body" }, body.EnumerateObject().Select(property => property.Name).ToArray());
        Assert.Equal(s_draft.Title, body.GetProperty("title").GetString());
        Assert.Equal(s_draft.Body, body.GetProperty("body").GetString());
    }

    /// <summary>
    /// Describes the repository from one read: its identity, who can read it and its page. A repository
    /// that reports no visibility word is read from its private flag.
    /// </summary>
    [Theory]
    [InlineData("public", false, RepositoryVisibility.Public)]
    [InlineData("private", true, RepositoryVisibility.Private)]
    [InlineData("internal", true, RepositoryVisibility.Internal)]
    [InlineData(null, true, RepositoryVisibility.Private)]
    [InlineData(null, false, RepositoryVisibility.Public)]
    public async Task Issues_DescribeTheRepositoryAndItsReadersWithoutWriting(string? visibility, bool isPrivate, RepositoryVisibility expected)
    {
        using var api = new GitHubTestApi { Respond = Respond(Repository(visibility: visibility, isPrivate: isPrivate)) };
        using GitHubTestConnection connection = api.Connect();

        IssueTargetDto target = await connection.Issues.GetTargetAsync(Origin, s_repository, CancellationToken.None);

        Assert.Equal(new IssueTargetDto(s_repository, expected, AcceptsIssues: true, new Uri("https://github.com/team/repo")), target);
        (HttpMethod Method, string Path, JsonElement Body) request = Assert.Single(api.Requests);
        Assert.Equal((HttpMethod.Get, RepositoryPath), (request.Method, request.Path));
    }

    /// <summary>
    /// Refuses a visibility word it does not know and a word that contradicts the private flag, for the read
    /// and for the write. Guessing could present a public repository as a private one.
    /// </summary>
    [Theory]
    [InlineData("secret", true)]
    [InlineData("public", true)]
    [InlineData("private", false)]
    [InlineData("internal", false)]
    public async Task Issues_RejectAnAnswerThatLeavesTheReadersUnclear(string visibility, bool isPrivate)
    {
        using var api = new GitHubTestApi { Respond = Respond(Repository(visibility: visibility, isPrivate: isPrivate)) };
        using GitHubTestConnection connection = api.Connect();

        PullRequestAccessException read = await Assert.ThrowsAsync<PullRequestAccessException>(() =>
            connection.Issues.GetTargetAsync(Origin, s_repository, CancellationToken.None));
        PullRequestAccessException write = await RefusedCreateAsync(connection, confirmed: RepositoryVisibility.Public);

        Assert.Equal(PullRequestFailureKind.InvalidResponse, read.Kind);
        Assert.Equal(PullRequestFailureKind.InvalidResponse, write.Kind);
        Assert.False(write.WriteMayHaveCompleted);
        Assert.All(api.Requests, request => Assert.Equal(HttpMethod.Get, request.Method));
    }

    /// <summary>
    /// Reports a repository with issues switched off, and an archived one, as taking no issues, and refuses
    /// to open an issue there as unsupported. Nothing is written.
    /// </summary>
    [Theory]
    [InlineData(false, false)]
    [InlineData(true, true)]
    public async Task Issues_RefuseARepositoryThatTakesNoIssues(bool hasIssues, bool archived)
    {
        using var api = new GitHubTestApi { Respond = Respond(Repository(hasIssues: hasIssues, archived: archived)) };
        using GitHubTestConnection connection = api.Connect();

        IssueTargetDto target = await connection.Issues.GetTargetAsync(Origin, s_repository, CancellationToken.None);
        PullRequestAccessException error = await RefusedCreateAsync(connection);

        Assert.False(target.AcceptsIssues);
        Assert.Equal(PullRequestFailureKind.UnsupportedOperation, error.Kind);
        Assert.All(api.Requests, request => Assert.Equal(HttpMethod.Get, request.Method));
    }

    /// <summary>
    /// Refuses to write when the repository is public and the author confirmed a narrower audience. The
    /// failure asks for a fresh observation.
    /// </summary>
    [Theory]
    [InlineData(RepositoryVisibility.Private)]
    [InlineData(RepositoryVisibility.Internal)]
    public async Task Issues_RefuseARepositoryWhoseVisibilityIsNotTheConfirmedOne(RepositoryVisibility confirmed)
    {
        using var api = new GitHubTestApi { Respond = Respond(Repository(visibility: "public", isPrivate: false)) };
        using GitHubTestConnection connection = api.Connect();

        PullRequestAccessException error = await RefusedCreateAsync(connection, confirmed: confirmed);

        Assert.Equal(PullRequestFailureKind.StaleRevision, error.Kind);
        Assert.False(error.WriteMayHaveCompleted);
        Assert.All(api.Requests, request => Assert.Equal(HttpMethod.Get, request.Method));
    }

    /// <summary>
    /// Refuses the read and the write with an identity mismatch when the origin now leads to a repository
    /// with another id, as after a rename whose old name was taken. Nothing is written.
    /// </summary>
    [Fact]
    public async Task Issues_RejectAnotherRepositoryBehindTheSameOrigin()
    {
        using var api = new GitHubTestApi { Respond = Respond(Repository(id: 999)) };
        using GitHubTestConnection connection = api.Connect();

        PullRequestAccessException read = await Assert.ThrowsAsync<PullRequestAccessException>(() =>
            connection.Issues.GetTargetAsync(Origin, s_repository, CancellationToken.None));
        PullRequestAccessException write = await RefusedCreateAsync(connection);

        Assert.Equal(PullRequestFailureKind.IdentityMismatch, read.Kind);
        Assert.Equal(PullRequestFailureKind.IdentityMismatch, write.Kind);
        Assert.All(api.Requests, request => Assert.Equal(HttpMethod.Get, request.Method));
    }

    /// <summary>
    /// Refuses an identity of another provider or without a usable id as invalid, and an identity of another
    /// owner as a mismatch. No credential is read and no request is sent.
    /// </summary>
    [Theory]
    [InlineData("ado", "https://github.com/team", "123", PullRequestFailureKind.Validation)]
    [InlineData("github", "https://github.com/team", "abc", PullRequestFailureKind.Validation)]
    [InlineData("github", "https://github.com/team", "0", PullRequestFailureKind.Validation)]
    [InlineData("github", "https://github.com/other", "123", PullRequestFailureKind.IdentityMismatch)]
    public async Task Issues_RejectAnUnusableIdentityBeforeCredentialsAreRead(
        string provider, string organization, string id, PullRequestFailureKind expected)
    {
        int credentialReads = 0;
        using var api = new GitHubTestApi();
        using GitHubTestConnection connection = api.Connect(() =>
        {
            credentialReads++;
            return "test-secret";
        });
        var repository = new ProviderRepositoryDto(provider, organization, id);

        PullRequestAccessException read = await Assert.ThrowsAsync<PullRequestAccessException>(() =>
            connection.Issues.GetTargetAsync(Origin, repository, CancellationToken.None));
        PullRequestAccessException write = await RefusedCreateAsync(connection, repository);

        Assert.Equal(expected, read.Kind);
        Assert.Equal(expected, write.Kind);
        Assert.Empty(api.Requests);
        Assert.Equal(0, credentialReads);
    }

    /// <summary>
    /// Refuses an origin of another provider as invalid input, without reading a credential.
    /// </summary>
    [Fact]
    public async Task Issues_RejectAnOriginOutsideGitHubBeforeCredentialsAreRead()
    {
        int credentialReads = 0;
        using var api = new GitHubTestApi();
        using GitHubTestConnection connection = api.Connect(() =>
        {
            credentialReads++;
            return "test-secret";
        });

        PullRequestAccessException error = await Assert.ThrowsAsync<PullRequestAccessException>(() =>
            connection.Issues.CreateAsync(AdoTestApi.Origin, s_repository, RepositoryVisibility.Private, s_draft, CancellationToken.None));

        Assert.Equal(PullRequestFailureKind.Validation, error.Kind);
        Assert.Empty(api.Requests);
        Assert.Equal(0, credentialReads);
    }

    /// <summary>
    /// Refuses a title of more than 256 characters and a text of more than 65536 as invalid input. No
    /// credential is read and no request is sent.
    /// </summary>
    [Theory]
    [InlineData(257, 10)]
    [InlineData(10, 65537)]
    public async Task Issues_RejectADraftGitHubCannotHoldBeforeCredentialsAreRead(int titleLength, int bodyLength)
    {
        int credentialReads = 0;
        using var api = new GitHubTestApi();
        using GitHubTestConnection connection = api.Connect(() =>
        {
            credentialReads++;
            return "test-secret";
        });
        var draft = new IssueDraftDto(new string('t', titleLength), new string('b', bodyLength));

        PullRequestAccessException error = await RefusedCreateAsync(connection, draft: draft);

        Assert.Equal(PullRequestFailureKind.Validation, error.Kind);
        Assert.Empty(api.Requests);
        Assert.Equal(0, credentialReads);
    }

    /// <summary>
    /// Sends a title of exactly 256 characters and a text of exactly 65536.
    /// </summary>
    [Fact]
    public async Task Issues_SendADraftOfExactlyTheLongestLength()
    {
        using var api = new GitHubTestApi { Respond = Respond() };
        using GitHubTestConnection connection = api.Connect();
        var draft = new IssueDraftDto(new string('t', 256), new string('b', 65536));

        await connection.Issues.CreateAsync(Origin, s_repository, RepositoryVisibility.Private, draft, CancellationToken.None);

        Assert.Single(api.Requests, request => request.Method == HttpMethod.Post);
    }

    /// <summary>
    /// Reports an issue with a lost response as unavailable, says that it may exist, and sends it exactly once.
    /// </summary>
    [Fact]
    public async Task Issues_DoNotReplayAnIssueWhoseAnswerWasLost()
    {
        using var api = new GitHubTestApi();
        api.SendResponse = _ => api.Requests.Last().Method == HttpMethod.Post
            ? throw new HttpRequestException("Response lost after dispatch.")
            : Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK) { Content = new StringContent(JsonSerializer.Serialize(Repository())) });
        using GitHubTestConnection connection = api.Connect();

        PullRequestAccessException error = await RefusedCreateAsync(connection);

        Assert.Equal(PullRequestFailureKind.Unavailable, error.Kind);
        Assert.True(error.WriteMayHaveCompleted);
        Assert.Single(api.Requests, request => request.Method == HttpMethod.Post);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task Issues_CancellationReportsWhetherThePostWasDispatched(bool duringPost)
    {
        using var caller = new CancellationTokenSource();
        using var api = new GitHubTestApi
        {
            Respond = Respond(),
            Hold = (path, token) =>
            {
                if (path == (duringPost ? IssuesPath : RepositoryPath))
                {
                    caller.Cancel();
                    token.ThrowIfCancellationRequested();
                }

                return Task.CompletedTask;
            }
        };
        using GitHubTestConnection connection = api.Connect();

        Task<IssueReferenceDto> interrupted = connection.Issues.CreateAsync(
            Origin, s_repository, RepositoryVisibility.Private, s_draft, caller.Token);

        if (duringPost)
        {
            PullRequestAccessException failure = await Assert.ThrowsAsync<PullRequestAccessException>(() => interrupted);
            Assert.True(failure.WriteMayHaveCompleted);
            Assert.Single(api.Requests, request => request.Method == HttpMethod.Post);
        }
        else
        {
            OperationCanceledException cancellation = await Assert.ThrowsAnyAsync<OperationCanceledException>(() => interrupted);
            Assert.Equal(caller.Token, cancellation.CancellationToken);
            Assert.DoesNotContain(api.Requests, request => request.Method == HttpMethod.Post);
            api.Hold = null;
            await connection.Issues.CreateAsync(Origin, s_repository, RepositoryVisibility.Private, s_draft, CancellationToken.None);
            Assert.Single(api.Requests, request => request.Method == HttpMethod.Post);
        }
    }

    /// <summary>
    /// Sends an issue exactly once when GitHub answers it with a gateway fault, and says that it may exist.
    /// </summary>
    [Fact]
    public async Task Issues_DoNotRepeatAnIssueAfterAGatewayFault()
    {
        using var api = new GitHubTestApi { Respond = Respond(issue: new HttpResponseMessage(HttpStatusCode.ServiceUnavailable)) };
        using GitHubTestConnection connection = api.Connect();

        PullRequestAccessException error = await RefusedCreateAsync(connection);

        Assert.Equal(PullRequestFailureKind.Unavailable, error.Kind);
        Assert.True(error.WriteMayHaveCompleted);
        Assert.Single(api.Requests, request => request.Method == HttpMethod.Post);
    }

    /// <summary>
    /// Says that GitHub accepted the issue when its receipt cannot be parsed, has no usable id or number,
    /// names another repository, or links to a page that is not HTTPS on github.com. The issue is not sent again.
    /// </summary>
    [Theory]
    [InlineData("{}")]
    [InlineData("not JSON")]
    [InlineData("""{"id":0,"number":7,"html_url":"https://github.com/team/repo/issues/7","repository_url":"https://api.github.com/repos/team/repo"}""")]
    [InlineData("""{"id":9001,"number":0,"html_url":"https://github.com/team/repo/issues/7","repository_url":"https://api.github.com/repos/team/repo"}""")]
    [InlineData("""{"id":9001,"number":7,"html_url":"https://github.com/team/repo/issues/7","repository_url":"https://api.github.com/repos/other/repo"}""")]
    [InlineData("""{"id":9001,"number":7,"html_url":"https://github.com/team/repo/issues/7","repository_url":"repos/team/repo"}""")]
    [InlineData("""{"id":9001,"number":7,"html_url":"https://github.com.example.org/team/repo/issues/7","repository_url":"https://api.github.com/repos/team/repo"}""")]
    [InlineData("""{"id":9001,"number":7,"html_url":"http://github.com/team/repo/issues/7","repository_url":"https://api.github.com/repos/team/repo"}""")]
    [InlineData("""{"id":9001,"number":7,"html_url":"javascript:alert(1)","repository_url":"https://api.github.com/repos/team/repo"}""")]
    public async Task Issues_ReportAnAcceptedIssueWhoseReceiptCannotBeTrusted(string answer)
    {
        using var api = new GitHubTestApi
        {
            Respond = Respond(issue: new HttpResponseMessage(HttpStatusCode.Created) { Content = new StringContent(answer) })
        };
        using GitHubTestConnection connection = api.Connect();

        PullRequestAccessException error = await RefusedCreateAsync(connection);

        Assert.Equal(PullRequestFailureKind.InvalidResponse, error.Kind);
        Assert.True(error.WriteMayHaveCompleted);
        Assert.Contains("accepted the write", error.Message, StringComparison.Ordinal);
        Assert.Single(api.Requests, request => request.Method == HttpMethod.Post);
    }

    /// <summary>
    /// Reports a refused issue by its recovery kind, as not written, and without the text GitHub sent.
    /// </summary>
    [Theory]
    [InlineData(HttpStatusCode.Forbidden, PullRequestFailureKind.Permission)]
    [InlineData(HttpStatusCode.NotFound, PullRequestFailureKind.Unavailable)]
    [InlineData(HttpStatusCode.Gone, PullRequestFailureKind.Unavailable)]
    [InlineData(HttpStatusCode.UnprocessableEntity, PullRequestFailureKind.Validation)]
    [InlineData(HttpStatusCode.TooManyRequests, PullRequestFailureKind.RateLimit)]
    public async Task Issues_ReportARefusedIssueAsNotWrittenAndWithoutProviderText(HttpStatusCode status, PullRequestFailureKind expected)
    {
        using var api = new GitHubTestApi
        {
            Respond = Respond(issue: new HttpResponseMessage(status)
            {
                Content = new StringContent(JsonSerializer.Serialize(new { message = ProviderText }))
            })
        };
        using GitHubTestConnection connection = api.Connect();

        PullRequestAccessException error = await RefusedCreateAsync(connection);

        Assert.Equal(expected, error.Kind);
        Assert.False(error.WriteMayHaveCompleted);
        Assert.DoesNotContain(ProviderText, error.Message, StringComparison.Ordinal);
        Assert.Single(api.Requests, request => request.Method == HttpMethod.Post);
    }

    /// <summary>
    /// Rejects a draft without a title or a text, and a title with a line break or another control character.
    /// </summary>
    [Theory]
    [InlineData("", "Text")]
    [InlineData(" ", "Text")]
    [InlineData("Title", "")]
    [InlineData("Title", " ")]
    [InlineData("Two\nlines", "Text")]
    [InlineData("Tab\tinside", "Text")]
    public void IssueDrafts_RejectBlankTextAndTitlesWithControlCharacters(string title, string body) =>
        Assert.Throws<ArgumentException>(() => new IssueDraftDto(title, body));

    private static Task<PullRequestAccessException> RefusedCreateAsync(
        GitHubTestConnection connection,
        ProviderRepositoryDto? repository = null,
        RepositoryVisibility confirmed = RepositoryVisibility.Private,
        IssueDraftDto? draft = null) =>
        Assert.ThrowsAsync<PullRequestAccessException>(() => connection.Issues.CreateAsync(
            Origin, repository ?? s_repository, confirmed, draft ?? s_draft, CancellationToken.None));

    /// <summary>
    /// Answers the read of the repository and the new issue, each with a default or with what a test supplies.
    /// </summary>
    private static Func<string, JsonElement, object?> Respond(object? repository = null, object? issue = null) => (path, _) => path switch
    {
        RepositoryPath => repository ?? Repository(),
        IssuesPath => issue ?? Issue(),
        _ => throw new InvalidOperationException("Unexpected API request: " + path)
    };

    private static object Repository(long id = 123, string? visibility = "private", bool isPrivate = true,
        bool hasIssues = true, bool archived = false) => new
        {
            id,
            owner = new { login = "Team" },
            @private = isPrivate,
            visibility,
            has_issues = hasIssues,
            archived,
            html_url = "https://github.com/team/repo"
        };

    private static object Issue() => new
    {
        id = 9001L,
        number = 7,
        html_url = "https://github.com/team/repo/issues/7",
        repository_url = "https://api.github.com/repos/team/repo"
    };
}

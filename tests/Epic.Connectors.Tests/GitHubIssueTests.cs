using System.Net;
using System.Text.Json;
using Epic.Reviews.Contracts.Issues;
using Epic.Reviews.Contracts.PullRequests;
using Epic.Workspace.Contracts;

namespace Epic.Connectors.Tests;

/// <summary>
/// Pins the GitHub issue write path: the repository and its readers are proven before a write, the issue is
/// sent once, and its receipt is checked before it is handed out.
/// </summary>
[Property("Requirement", "github-issues")]
public sealed class GitHubIssueTests : IDisposable
{
    private const string Origin = "https://github.com/team/repo";
    private const string RepositoryPath = "/repos/team/repo";
    private const string IssuesPath = "/repos/team/repo/issues";
    private const string ProviderText = "provider-detail-that-must-stay-inside";

    private static readonly ProviderRepositoryDto s_repository = GitHubTestApi.Identity().Repository;
    private static readonly IssueDraftDto s_draft = new("Order handler dereferences null", "The handler reads `order.Id` before the null check.");
    private readonly GitHubTestApi _api = new();
    private GitHubTestConnection Sut => _api.Connect();

    public void Dispose() => _api.Dispose();

    /// <summary>
    /// Reads the repository, then posts one issue that carries the title and the text and nothing else. The
    /// reference names the repository the caller asked for, the number, the native id and the page of the issue.
    /// </summary>
    [Test]
    public async Task Issues_OpenOneIssueWithExactlyTheApprovedTitleAndText()
    {
        // Arrange
        _api.Respond = Respond();
        using GitHubTestConnection connection = Sut;

        // Act
        IssueReferenceDto issue = await connection.Issues.CreateAsync(
            Origin, s_repository, RepositoryVisibility.Private, s_draft, CancellationToken.None);

        // Assert
        await Assert.That(issue).IsEqualTo(new IssueReferenceDto(s_repository, 7, "9001", new Uri("https://github.com/team/repo/issues/7")));
        await Assert.That(_api.Requests.Select(request => (request.Method, request.Path)).ToArray()).IsEquivalentTo(new[] { (HttpMethod.Get, RepositoryPath), (HttpMethod.Post, IssuesPath) }, CollectionOrdering.Matching);
        JsonElement body = _api.Requests.Last().Body;
        await Assert.That(body.EnumerateObject().Select(property => property.Name).ToArray()).IsEquivalentTo(new[] { "title", "body" }, CollectionOrdering.Matching);
        await Assert.That(body.GetProperty("title").GetString()).IsEqualTo(s_draft.Title);
        await Assert.That(body.GetProperty("body").GetString()).IsEqualTo(s_draft.Body);
    }

    /// <summary>
    /// Describes the repository from one read: its identity, who can read it and its page.
    /// </summary>
    [Test]
    [Arguments("public", false, RepositoryVisibility.Public)]
    [Arguments("private", true, RepositoryVisibility.Private)]
    [Arguments("internal", true, RepositoryVisibility.Internal)]
    public async Task Issues_DescribeTheRepositoryAndItsReadersWithoutWriting(string? visibility, bool isPrivate, RepositoryVisibility expected)
    {
        // Arrange
        _api.Respond = Respond(Repository(visibility: visibility, isPrivate: isPrivate));
        using GitHubTestConnection connection = Sut;

        // Act
        IssueTargetDto target = await connection.Issues.GetTargetAsync(Origin, s_repository, CancellationToken.None);

        // Assert
        await Assert.That(target).IsEqualTo(new IssueTargetDto(s_repository, expected, AcceptsIssues: true, new Uri("https://github.com/team/repo")));
        (HttpMethod Method, string Path, JsonElement Body) request = await Assert.That(_api.Requests).HasSingleItem();
        await Assert.That((request.Method, request.Path)).IsEqualTo((HttpMethod.Get, RepositoryPath));
    }

    /// <summary>
    /// Refuses a visibility word it does not know and a word that contradicts the private flag, for the read
    /// and for the write. Guessing could present a public repository as a private one.
    /// </summary>
    [Test]
    [Arguments(null, true)]
    [Arguments(null, false)]
    [Arguments("secret", true)]
    [Arguments("public", true)]
    [Arguments("private", false)]
    [Arguments("internal", false)]
    public async Task Issues_RejectAnAnswerThatLeavesTheReadersUnclear(string? visibility, bool isPrivate)
    {
        // Arrange
        _api.Respond = Respond(Repository(visibility: visibility, isPrivate: isPrivate));
        using GitHubTestConnection connection = Sut;

        // Act
        Func<Task> act = () =>
            connection.Issues.GetTargetAsync(Origin, s_repository, CancellationToken.None);

        // Assert
        PullRequestAccessException read = (await Assert.That(act).ThrowsExactly<PullRequestAccessException>())!;
        PullRequestAccessException write = await RefusedCreateAsync(connection, confirmed: RepositoryVisibility.Public);

        await Assert.That(read.Kind).IsEqualTo(PullRequestFailureKind.InvalidResponse);
        await Assert.That(write.Kind).IsEqualTo(PullRequestFailureKind.InvalidResponse);
        await Assert.That(write.WriteMayHaveCompleted).IsFalse();
        foreach ((HttpMethod Method, string Path, JsonElement Body) request in _api.Requests)
        {
            await Assert.That(request.Method).IsEqualTo(HttpMethod.Get);
        }
    }

    /// <summary>
    /// Reports a repository with issues switched off, and an archived one, as taking no issues, and refuses
    /// to open an issue there as unsupported. Nothing is written.
    /// </summary>
    [Test]
    [Arguments(false, false)]
    [Arguments(true, true)]
    public async Task Issues_RefuseARepositoryThatTakesNoIssues(bool hasIssues, bool archived)
    {
        // Arrange
        _api.Respond = Respond(Repository(hasIssues: hasIssues, archived: archived));
        using GitHubTestConnection connection = Sut;

        IssueTargetDto target = await connection.Issues.GetTargetAsync(Origin, s_repository, CancellationToken.None);

        // Act
        PullRequestAccessException error = await RefusedCreateAsync(connection);

        // Assert
        await Assert.That(target.AcceptsIssues).IsFalse();
        await Assert.That(error.Kind).IsEqualTo(PullRequestFailureKind.UnsupportedOperation);
        foreach ((HttpMethod Method, string Path, JsonElement Body) request in _api.Requests)
        {
            await Assert.That(request.Method).IsEqualTo(HttpMethod.Get);
        }
    }

    /// <summary>
    /// Refuses to write when the repository is public and the author confirmed a narrower audience. The
    /// failure asks for a fresh observation.
    /// </summary>
    [Test]
    [Arguments(RepositoryVisibility.Private)]
    [Arguments(RepositoryVisibility.Internal)]
    public async Task Issues_RefuseARepositoryWhoseVisibilityIsNotTheConfirmedOne(RepositoryVisibility confirmed)
    {
        // Arrange
        _api.Respond = Respond(Repository(visibility: "public", isPrivate: false));
        using GitHubTestConnection connection = Sut;

        // Act
        PullRequestAccessException error = await RefusedCreateAsync(connection, confirmed: confirmed);

        // Assert
        await Assert.That(error.Kind).IsEqualTo(PullRequestFailureKind.StaleRevision);
        await Assert.That(error.WriteMayHaveCompleted).IsFalse();
        foreach ((HttpMethod Method, string Path, JsonElement Body) request in _api.Requests)
        {
            await Assert.That(request.Method).IsEqualTo(HttpMethod.Get);
        }
    }

    /// <summary>
    /// Refuses the read and the write with an identity mismatch when the origin now leads to a repository
    /// with another id, as after a rename whose old name was taken. Nothing is written.
    /// </summary>
    [Test]
    public async Task Issues_RejectAnotherRepositoryBehindTheSameOrigin()
    {
        // Arrange
        _api.Respond = Respond(Repository(id: 999));
        using GitHubTestConnection connection = Sut;

        // Act
        Func<Task> act = () =>
            connection.Issues.GetTargetAsync(Origin, s_repository, CancellationToken.None);

        // Assert
        PullRequestAccessException read = (await Assert.That(act).ThrowsExactly<PullRequestAccessException>())!;
        PullRequestAccessException write = await RefusedCreateAsync(connection);

        await Assert.That(read.Kind).IsEqualTo(PullRequestFailureKind.IdentityMismatch);
        await Assert.That(write.Kind).IsEqualTo(PullRequestFailureKind.IdentityMismatch);
        foreach ((HttpMethod Method, string Path, JsonElement Body) request in _api.Requests)
        {
            await Assert.That(request.Method).IsEqualTo(HttpMethod.Get);
        }
    }

    /// <summary>
    /// Refuses an identity of another provider or without a usable id as invalid, and an identity of another
    /// owner as a mismatch. No credential is read and no request is sent.
    /// </summary>
    [Test]
    [Arguments("ado", "https://github.com/team", "123", PullRequestFailureKind.Validation)]
    [Arguments("github", "https://github.com/team", "abc", PullRequestFailureKind.Validation)]
    [Arguments("github", "https://github.com/team", "0", PullRequestFailureKind.Validation)]
    [Arguments("github", "https://github.com/other", "123", PullRequestFailureKind.IdentityMismatch)]
    public async Task Issues_RejectAnUnusableIdentityBeforeCredentialsAreRead(
        string provider, string organization, string id, PullRequestFailureKind expected)
    {
        // Arrange
        int credentialReads = 0;
        using GitHubTestConnection connection = _api.Connect(() =>
        {
            credentialReads++;
            return "test-secret";
        });
        var repository = new ProviderRepositoryDto(provider, organization, id);

        // Act
        Func<Task> act = () =>
            connection.Issues.GetTargetAsync(Origin, repository, CancellationToken.None);

        // Assert
        PullRequestAccessException read = (await Assert.That(act).ThrowsExactly<PullRequestAccessException>())!;
        PullRequestAccessException write = await RefusedCreateAsync(connection, repository);

        await Assert.That(read.Kind).IsEqualTo(expected);
        await Assert.That(write.Kind).IsEqualTo(expected);
        await Assert.That(_api.Requests).IsEmpty();
        await Assert.That(credentialReads).IsEqualTo(0);
    }

    /// <summary>
    /// Refuses an origin of another provider as invalid input, without reading a credential.
    /// </summary>
    [Test]
    public async Task Issues_RejectAnOriginOutsideGitHubBeforeCredentialsAreRead()
    {
        // Arrange
        int credentialReads = 0;
        using GitHubTestConnection connection = _api.Connect(() =>
        {
            credentialReads++;
            return "test-secret";
        });

        // Act
        Func<Task> act = () =>
            connection.Issues.CreateAsync(AdoTestApi.Origin, s_repository, RepositoryVisibility.Private, s_draft, CancellationToken.None);

        // Assert
        PullRequestAccessException error = (await Assert.That(act).ThrowsExactly<PullRequestAccessException>())!;

        await Assert.That(error.Kind).IsEqualTo(PullRequestFailureKind.Validation);
        await Assert.That(_api.Requests).IsEmpty();
        await Assert.That(credentialReads).IsEqualTo(0);
    }

    /// <summary>
    /// Refuses a title of more than 256 characters and a text of more than 65536 as invalid input. No
    /// credential is read and no request is sent.
    /// </summary>
    [Test]
    [Arguments(257, 10)]
    [Arguments(10, 65537)]
    public async Task Issues_RejectADraftGitHubCannotHoldBeforeCredentialsAreRead(int titleLength, int bodyLength)
    {
        // Arrange
        int credentialReads = 0;
        using GitHubTestConnection connection = _api.Connect(() =>
        {
            credentialReads++;
            return "test-secret";
        });
        var draft = new IssueDraftDto(new string('t', titleLength), new string('b', bodyLength));

        // Act
        PullRequestAccessException error = await RefusedCreateAsync(connection, draft: draft);

        // Assert
        await Assert.That(error.Kind).IsEqualTo(PullRequestFailureKind.Validation);
        await Assert.That(_api.Requests).IsEmpty();
        await Assert.That(credentialReads).IsEqualTo(0);
    }

    /// <summary>
    /// Sends a title of exactly 256 characters and a text of exactly 65536.
    /// </summary>
    [Test]
    public async Task Issues_SendADraftOfExactlyTheLongestLength()
    {
        // Arrange
        _api.Respond = Respond();
        using GitHubTestConnection connection = Sut;
        var draft = new IssueDraftDto(new string('t', 256), new string('b', 65536));

        await connection.Issues.CreateAsync(Origin, s_repository, RepositoryVisibility.Private, draft, CancellationToken.None);

        // Act
        IEnumerable<(HttpMethod Method, string Path, JsonElement Body)> actual = _api.Requests.Where(request => request.Method == HttpMethod.Post);

        // Assert
        await Assert.That(actual).HasSingleItem();
    }

    /// <summary>
    /// Reports an issue with a lost response as unavailable, says that it may exist, and sends it exactly once.
    /// </summary>
    [Test]
    public async Task Issues_DoNotReplayAnIssueWhoseAnswerWasLost()
    {
        // Arrange
        _api.SendResponse = _ => _api.Requests.Last().Method == HttpMethod.Post
            ? throw new HttpRequestException("Response lost after dispatch.")
            : Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK) { Content = new StringContent(JsonSerializer.Serialize(Repository())) });
        using GitHubTestConnection connection = Sut;

        // Act
        PullRequestAccessException error = await RefusedCreateAsync(connection);

        // Assert
        await Assert.That(error.Kind).IsEqualTo(PullRequestFailureKind.Unavailable);
        await Assert.That(error.WriteMayHaveCompleted).IsTrue();
        await Assert.That(_api.Requests.Where(request => request.Method == HttpMethod.Post)).HasSingleItem();
    }

    [Test]
    [Arguments(false)]
    [Arguments(true)]
    public async Task Issues_CancellationReportsWhetherThePostWasDispatched(bool duringPost)
    {
        // Arrange
        using var caller = new CancellationTokenSource();
        _api.Respond = Respond();
        _api.Hold = (path, token) =>
            {
                if (path == (duringPost ? IssuesPath : RepositoryPath))
                {
                    caller.Cancel();
                    token.ThrowIfCancellationRequested();
                }

                return Task.CompletedTask;
            };
        using GitHubTestConnection connection = Sut;

        // Act
        Task<IssueReferenceDto> interrupted = connection.Issues.CreateAsync(
            Origin, s_repository, RepositoryVisibility.Private, s_draft, caller.Token);

        // Assert
        if (duringPost)
        {
            PullRequestAccessException failure = (await Assert.That(() => interrupted).ThrowsExactly<PullRequestAccessException>())!;
            await Assert.That(failure.WriteMayHaveCompleted).IsTrue();
            await Assert.That(_api.Requests.Where(request => request.Method == HttpMethod.Post)).HasSingleItem();
        }
        else
        {
            OperationCanceledException cancellation = (await Assert.That(() => interrupted).Throws<OperationCanceledException>())!;
            await Assert.That(cancellation.CancellationToken).IsEqualTo(caller.Token);
            await Assert.That(_api.Requests).DoesNotContain(request => request.Method == HttpMethod.Post);
            _api.Hold = null;
            await connection.Issues.CreateAsync(Origin, s_repository, RepositoryVisibility.Private, s_draft, CancellationToken.None);
            await Assert.That(_api.Requests.Where(request => request.Method == HttpMethod.Post)).HasSingleItem();
        }
    }

    /// <summary>
    /// Sends an issue exactly once when GitHub answers it with a gateway fault, and says that it may exist.
    /// </summary>
    [Test]
    public async Task Issues_DoNotRepeatAnIssueAfterAGatewayFault()
    {
        // Arrange
        _api.Respond = Respond(issue: new HttpResponseMessage(HttpStatusCode.ServiceUnavailable));
        using GitHubTestConnection connection = Sut;

        // Act
        PullRequestAccessException error = await RefusedCreateAsync(connection);

        // Assert
        await Assert.That(error.Kind).IsEqualTo(PullRequestFailureKind.Unavailable);
        await Assert.That(error.WriteMayHaveCompleted).IsTrue();
        await Assert.That(_api.Requests.Where(request => request.Method == HttpMethod.Post)).HasSingleItem();
    }

    /// <summary>
    /// Says that GitHub accepted the issue when its receipt cannot be parsed, has no usable id or number,
    /// names another repository, or links to a page that is not HTTPS on github.com. The issue is not sent again.
    /// </summary>
    [Test]
    [Arguments("{}")]
    [Arguments("not JSON")]
    [Arguments("""{"id":0,"number":7,"html_url":"https://github.com/team/repo/issues/7","repository_url":"https://api.github.com/repos/team/repo"}""")]
    [Arguments("""{"id":9001,"number":0,"html_url":"https://github.com/team/repo/issues/7","repository_url":"https://api.github.com/repos/team/repo"}""")]
    [Arguments("""{"id":9001,"number":7,"html_url":"https://github.com/team/repo/issues/7","repository_url":"https://api.github.com/repos/other/repo"}""")]
    [Arguments("""{"id":9001,"number":7,"html_url":"https://github.com/team/repo/issues/7","repository_url":"repos/team/repo"}""")]
    [Arguments("""{"id":9001,"number":7,"html_url":"https://github.com.example.org/team/repo/issues/7","repository_url":"https://api.github.com/repos/team/repo"}""")]
    [Arguments("""{"id":9001,"number":7,"html_url":"http://github.com/team/repo/issues/7","repository_url":"https://api.github.com/repos/team/repo"}""")]
    [Arguments("""{"id":9001,"number":7,"html_url":"javascript:alert(1)","repository_url":"https://api.github.com/repos/team/repo"}""")]
    public async Task Issues_ReportAnAcceptedIssueWhoseReceiptCannotBeTrusted(string answer)
    {
        // Arrange
        _api.Respond = Respond(issue: new HttpResponseMessage(HttpStatusCode.Created) { Content = new StringContent(answer) });
        using GitHubTestConnection connection = Sut;

        // Act
        PullRequestAccessException error = await RefusedCreateAsync(connection);

        // Assert
        await Assert.That(error.Kind).IsEqualTo(PullRequestFailureKind.InvalidResponse);
        await Assert.That(error.WriteMayHaveCompleted).IsTrue();
        await Assert.That(error.Message).Contains("accepted the write", StringComparison.Ordinal);
        await Assert.That(_api.Requests.Where(request => request.Method == HttpMethod.Post)).HasSingleItem();
    }

    /// <summary>
    /// Reports a refused issue by its recovery kind, as not written, and without the text GitHub sent.
    /// </summary>
    [Test]
    [Arguments(HttpStatusCode.Forbidden, PullRequestFailureKind.Permission)]
    [Arguments(HttpStatusCode.NotFound, PullRequestFailureKind.Unavailable)]
    [Arguments(HttpStatusCode.Gone, PullRequestFailureKind.Unavailable)]
    [Arguments(HttpStatusCode.UnprocessableEntity, PullRequestFailureKind.Validation)]
    [Arguments(HttpStatusCode.TooManyRequests, PullRequestFailureKind.RateLimit)]
    public async Task Issues_ReportARefusedIssueAsNotWrittenAndWithoutProviderText(HttpStatusCode status, PullRequestFailureKind expected)
    {
        // Arrange
        _api.Respond = Respond(issue: new HttpResponseMessage(status)
        {
            Content = new StringContent(JsonSerializer.Serialize(new { message = ProviderText }))
        });
        using GitHubTestConnection connection = Sut;

        // Act
        PullRequestAccessException error = await RefusedCreateAsync(connection);

        // Assert
        await Assert.That(error.Kind).IsEqualTo(expected);
        await Assert.That(error.WriteMayHaveCompleted).IsFalse();
        await Assert.That(error.Message).DoesNotContain(ProviderText, StringComparison.Ordinal);
        await Assert.That(_api.Requests.Where(request => request.Method == HttpMethod.Post)).HasSingleItem();
    }

    /// <summary>
    /// Rejects a draft without a title or a text, and a title with a line break or another control character.
    /// </summary>
    [Test]
    [Arguments("", "Text")]
    [Arguments(" ", "Text")]
    [Arguments("Title", "")]
    [Arguments("Title", " ")]
    [Arguments("Two\nlines", "Text")]
    [Arguments("Tab\tinside", "Text")]
    public async Task IssueDrafts_RejectBlankTextAndTitlesWithControlCharacters(string title, string body)
    {
        // Arrange

        // Act
        Func<IssueDraftDto> act = () => new IssueDraftDto(title, body);

        // Assert
        await Assert.That(act).ThrowsExactly<ArgumentException>();
    }

    private static async Task<PullRequestAccessException> RefusedCreateAsync(
        GitHubTestConnection connection,
        ProviderRepositoryDto? repository = null,
        RepositoryVisibility confirmed = RepositoryVisibility.Private,
        IssueDraftDto? draft = null) =>
        (await Assert.That(() => connection.Issues.CreateAsync(
            Origin, repository ?? s_repository, confirmed, draft ?? s_draft, CancellationToken.None)).ThrowsExactly<PullRequestAccessException>())!;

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

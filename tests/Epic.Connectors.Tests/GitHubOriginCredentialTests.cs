using System.Net;
using System.Text;
using System.Text.Json;
using Epic.Connectors.GitHub;
using Epic.Connectors.GitHub.Transport;
using Epic.Reviews.Contracts.Comments;
using Epic.Reviews.Contracts.Issues;
using Epic.Reviews.Contracts.PullRequests;
using Epic.Workspace.Contracts;
using Epic.Workspace.Data.Providers;

namespace Epic.Connectors.Tests;

/// <summary>
/// Pins where a Reviews call gets its credential: from the policy of its host, asked for the repository the
/// call addresses and for what the call does there.
/// </summary>
[Property("Requirement", "provider-credential-grants")]
public sealed class GitHubOriginCredentialTests
{
    private const string Origin = "https://github.com/team/repo.git";
    private const string Repository = "https://github.com/team/repo";
    private const string SecondaryLimit = "You have exceeded a secondary rate limit. Please wait a few minutes before you try again.";

    /// <summary>
    /// Sends each call with the credential of the repository in its address, whatever the checkout wrote.
    /// </summary>
    [Test]
    public async Task ReviewCalls_SendTheCredentialOfTheRepositoryTheyAddress(CancellationToken cancellationToken)
    {
        var policy = new OriginPolicy(request => ProviderCredential.Installation("GitHub",
            request.Origin.AbsoluteUri == Repository ? "installation-team" : "installation-other"));
        using var api = new RecordingApi((_, _) => Array.Empty<object>());
        using var transport = new GitHubTransport(api, TimeProvider.System);
        var connector = GitHubConnector.Create(transport, policy);

        await connector.PullRequests.ListActiveAsync("https://github.com/Team/Repo.git", cancellationToken);
        await connector.PullRequests.ListActiveAsync("git@github.com:Other/Ledger.git", cancellationToken);

        await Assert.That(api.Sent.Select(sent => (sent.Path.Split('?')[0], sent.Token))).IsEquivalentTo(new (string, string?)[]
        {
            ("/repos/Team/Repo/pulls", "installation-team"),
            ("/repos/Other/Ledger/pulls", "installation-other")
        }, CollectionOrdering.Matching);
        await Assert.That(policy.Asked).IsEquivalentTo(new[]
        {
            new ProviderOriginCredentialRequest("GitHub", new Uri(Repository), ProviderAccessKind.Reviews),
            new ProviderOriginCredentialRequest("GitHub", new Uri("https://github.com/other/ledger"), ProviderAccessKind.Reviews)
        }, CollectionOrdering.Matching);
    }

    /// <summary>
    /// Sends the one configured token of a host for every repository, as before a policy could differ.
    /// </summary>
    [Test]
    public async Task ReviewCalls_OfAHostWithOneConfiguredToken_SendThatTokenForEveryRepository(CancellationToken cancellationToken)
    {
        var credentials = new ProviderCredentials(null, name => name == "EPIC_GITHUB_TOKEN" ? "host-fixture" : null);
        using var api = new RecordingApi((_, _) => Array.Empty<object>());
        using var transport = new GitHubTransport(api, TimeProvider.System);
        var connector = GitHubConnector.Create(transport, credentials);

        await connector.PullRequests.ListActiveAsync(Origin, cancellationToken);
        await connector.PullRequests.ListActiveAsync("https://github.com/other/ledger", cancellationToken);

        await Assert.That(api.Sent.Select(sent => sent.Token)).IsEquivalentTo(new string?[] { "host-fixture", "host-fixture" });
    }

    /// <summary>
    /// Reads pull request evidence, over REST and GraphQL, with review access and nothing more.
    /// </summary>
    [Test]
    public async Task Details_AskForReviewAccessOnly(CancellationToken cancellationToken)
    {
        var policy = new OriginPolicy(_ => ProviderCredential.Installation("GitHub", "installation-team"));
        using var api = new RecordingApi((path, body) => GitHubTestApi.Detail(path, body));
        using var transport = new GitHubTransport(api, TimeProvider.System);
        var connector = GitHubConnector.Create(transport, policy);

        await connector.PullRequests.GetDetailsAsync(Origin, GitHubTestApi.Identity(), cancellationToken);

        await Assert.That(api.Sent.Select(sent => sent.Path)).Contains("/graphql");
        await Assert.That(api.Sent).All(sent => sent.Token == "installation-team");
        await Assert.That(policy.Asked.Length).IsEqualTo(api.Sent.Length);
        await Assert.That(policy.Asked).All(asked => asked == new ProviderOriginCredentialRequest("GitHub", new Uri(Repository), ProviderAccessKind.Reviews));
    }

    /// <summary>
    /// Asks for the right to write a comment for the write alone. The reads that admit it ask for review access.
    /// </summary>
    [Test]
    public async Task CommentWrites_AskForCommentAccess_AndTheirReadsForReviewAccess(CancellationToken cancellationToken)
    {
        var policy = new OriginPolicy(request => ProviderCredential.Installation("GitHub", "installation-" + request.Access));
        using var api = new RecordingApi((path, _) => path == "/repos/team/repo/pulls/42"
            ? GitHubTestApi.Pull()
            : new { id = 10, pull_request_url = "https://api.github.com/repos/team/repo/pulls/42", issue_url = "https://api.github.com/repos/team/repo/issues/42" });
        using var transport = new GitHubTransport(api, TimeProvider.System);
        IPullRequestCommentService comments = GitHubConnector.Create(transport, policy).Comments;

        CommentReferenceDto comment = await comments.PostAsync(Origin, GitHubTestApi.Identity(), "Body", null, cancellationToken);
        await comments.EditAsync(Origin, comment, "Changed", cancellationToken);
        await comments.DeleteAsync(Origin, comment, cancellationToken);

        await Assert.That(api.Sent.Select(sent => (sent.Method, sent.Path, sent.Token))).IsEquivalentTo(new (HttpMethod, string, string?)[]
        {
            (HttpMethod.Get, "/repos/team/repo/pulls/42", "installation-Reviews"),
            (HttpMethod.Post, "/repos/team/repo/issues/42/comments", "installation-Comment"),
            (HttpMethod.Get, "/repos/team/repo/pulls/42", "installation-Reviews"),
            (HttpMethod.Get, "/repos/team/repo/issues/comments/10", "installation-Reviews"),
            (HttpMethod.Patch, "/repos/team/repo/issues/comments/10", "installation-Comment"),
            (HttpMethod.Get, "/repos/team/repo/pulls/42", "installation-Reviews"),
            (HttpMethod.Get, "/repos/team/repo/issues/comments/10", "installation-Reviews"),
            (HttpMethod.Delete, "/repos/team/repo/issues/comments/10", "installation-Comment")
        }, CollectionOrdering.Matching);
        await Assert.That(policy.Asked).All(asked => asked.Origin == new Uri(Repository));
    }

    /// <summary>
    /// Asks for the right to open an issue for the write alone. Reading who the repository is asks for discovery.
    /// </summary>
    [Test]
    public async Task IssueWrite_AsksForIssueAccess_AndItsTargetReadForDiscovery(CancellationToken cancellationToken)
    {
        var policy = new OriginPolicy(request => ProviderCredential.Installation("GitHub", "installation-" + request.Access));
        using var api = new RecordingApi((path, _) => path == "/repos/team/repo"
            ? new { id = 123L, owner = new { login = "Team" }, @private = true, visibility = "private", has_issues = true, archived = false, html_url = Repository }
            : new { id = 9001L, number = 7, html_url = Repository + "/issues/7", repository_url = "https://api.github.com/repos/team/repo" });
        using var transport = new GitHubTransport(api, TimeProvider.System);
        var connector = GitHubConnector.Create(transport, policy);

        await connector.Issues.CreateAsync(Origin, GitHubTestApi.Identity().Repository, RepositoryVisibility.Private,
            new IssueDraftDto("Order handler dereferences null", "The handler reads the order before the null check."), cancellationToken);

        await Assert.That(api.Sent.Select(sent => (sent.Method, sent.Path, sent.Token))).IsEquivalentTo(new (HttpMethod, string, string?)[]
        {
            (HttpMethod.Get, "/repos/team/repo", "installation-Discover"),
            (HttpMethod.Post, "/repos/team/repo/issues", "installation-Issue")
        }, CollectionOrdering.Matching);
        await Assert.That(policy.Asked).All(asked => asked.Origin == new Uri(Repository));
    }

    /// <summary>
    /// Asks for discovery in the account when a call lists its repositories and addresses none of them.
    /// </summary>
    [Test]
    public async Task RepositoryDiscovery_AsksForTheAccount(CancellationToken cancellationToken)
    {
        var policy = new OriginPolicy(_ => ProviderCredential.Installation("GitHub", "installation-team"));
        using var api = new RecordingApi((_, _) => new
        {
            data = new
            {
                repositoryOwner = new
                {
                    repositories = new
                    {
                        nodes = new[] { new { fullDatabaseId = "123", name = "repo", defaultBranchRef = new { name = "main" }, url = Repository } },
                        pageInfo = new { hasNextPage = false, endCursor = (string?)null }
                    }
                }
            }
        });
        using var transport = new GitHubTransport(api, TimeProvider.System);
        var connector = GitHubConnector.Create(transport, policy);

        await connector.Repositories.ListAsync("Team", cancellationToken);

        await Assert.That(api.Sent.Select(sent => (sent.Path, sent.Token))).IsEquivalentTo(new (string, string?)[] { ("/graphql", "installation-team") });
        await Assert.That(policy.Asked).IsEquivalentTo(new[]
        {
            new ProviderOriginCredentialRequest("GitHub", new Uri("https://github.com/team"), ProviderAccessKind.Discover)
        });
    }

    /// <summary>
    /// Tells the policy once that GitHub refused the token it issued, and not for an answer that refuses no token.
    /// </summary>
    [Test]
    [Arguments(HttpStatusCode.Unauthorized, false, PullRequestFailureKind.Authentication, 1)]
    [Arguments(HttpStatusCode.Forbidden, false, PullRequestFailureKind.Permission, 1)]
    [Arguments(HttpStatusCode.Forbidden, true, PullRequestFailureKind.RateLimit, 0)]
    [Arguments(HttpStatusCode.NotFound, false, PullRequestFailureKind.Unavailable, 0)]
    public async Task RefusedCredential_IsReportedToItsPolicyOnce(HttpStatusCode status, bool throttled, PullRequestFailureKind kind, int refusals,
        CancellationToken cancellationToken)
    {
        var issued = new List<ProviderCredential>();
        var policy = new OriginPolicy(_ =>
        {
            issued.Add(ProviderCredential.Installation("GitHub", "installation-team"));
            return issued[^1];
        });
        using var api = new RecordingApi((_, _) =>
        {
            var response = new HttpResponseMessage(status) { Content = new StringContent("{}") };
            if (throttled)
            {
                response.Headers.TryAddWithoutValidation("X-RateLimit-Remaining", "0");
            }

            return response;
        });
        using var transport = new GitHubTransport(api, TimeProvider.System);
        var connector = GitHubConnector.Create(transport, policy);

        PullRequestAccessException? failure = await Assert.That(() =>
            connector.PullRequests.GetAsync(Origin, GitHubTestApi.Identity(), cancellationToken)).ThrowsExactly<PullRequestAccessException>();

        await Assert.That(failure!.Kind).IsEqualTo(kind);
        await Assert.That(failure.ToString()).DoesNotContain("installation-team", StringComparison.Ordinal);
        await Assert.That(issued).HasSingleItem();
        await Assert.That(policy.Refusals.Length).IsEqualTo(refusals);
        await Assert.That(policy.Refusals).All(refused => ReferenceEquals(refused, issued[0]));
    }

    /// <summary>
    /// Reports a 403 whose message alone names a secondary rate limit as a rate limit and not to the policy:
    /// no token was refused. Another message, and one beyond the size that is read, stay a refusal.
    /// </summary>
    [Test]
    [Arguments(SecondaryLimit, false, PullRequestFailureKind.RateLimit, 0)]
    [Arguments("Resource not accessible by integration", false, PullRequestFailureKind.Permission, 1)]
    [Arguments(SecondaryLimit, true, PullRequestFailureKind.Permission, 1)]
    public async Task Forbidden_ThatOnlyItsMessageCallsASecondaryLimit_IsNoRefusedCredential(string message, bool oversized,
        PullRequestFailureKind kind, int refusals, CancellationToken cancellationToken)
    {
        var policy = new OriginPolicy(_ => ProviderCredential.Installation("GitHub", "installation-team"));
        using var api = new RecordingApi((_, _) => Forbidden(new StringContent(
            JsonSerializer.Serialize(new { message }).PadRight(oversized ? 32 * 1024 : 0), Encoding.UTF8, "application/json")));
        using var transport = new GitHubTransport(api, TimeProvider.System);
        var connector = GitHubConnector.Create(transport, policy);

        PullRequestAccessException? failure = await Assert.That(() =>
            connector.PullRequests.GetAsync(Origin, GitHubTestApi.Identity(), cancellationToken)).ThrowsExactly<PullRequestAccessException>();

        await Assert.That(failure!.Kind).IsEqualTo(kind);
        await Assert.That(api.Sent).HasSingleItem();
        await Assert.That(policy.Refusals.Length).IsEqualTo(refusals);
    }

    /// <summary>
    /// Takes a 403 whose message is not valid text, a lone surrogate or a byte that is no UTF-8, for a 403 without
    /// a message: the refusal its status states. No exception of the JSON reader reaches the caller.
    /// </summary>
    [Test]
    [Arguments(new byte[] { 0x5C, 0x75, 0x64, 0x38, 0x30, 0x30 })]
    [Arguments(new byte[] { 0xFF })]
    public async Task Forbidden_WhoseMessageIsNoValidText_IsARefusedCredential(byte[] message, CancellationToken cancellationToken)
    {
        // Arrange
        byte[] body = [.. "{\"message\":\""u8, .. message, .. "\"}"u8];
        var policy = new OriginPolicy(_ => ProviderCredential.Installation("GitHub", "installation-team"));
        using var api = new RecordingApi((_, _) => Forbidden(new ByteArrayContent(body)));
        using var transport = new GitHubTransport(api, TimeProvider.System);
        var connector = GitHubConnector.Create(transport, policy);

        // Act
        PullRequestAccessException? failure = await Assert.That(() =>
            connector.PullRequests.GetAsync(Origin, GitHubTestApi.Identity(), cancellationToken)).ThrowsExactly<PullRequestAccessException>();

        // Assert
        await Assert.That(failure!.Kind).IsEqualTo(PullRequestFailureKind.Permission);
        await Assert.That(api.Sent).HasSingleItem();
        await Assert.That(policy.Refusals).HasSingleItem();
    }

    /// <summary>
    /// Takes a 403 for a rate limit by the presence of its wait, also when the wait has a value that cannot be
    /// read. The call names the documented minimum of GitHub, is not sent again and refuses no token.
    /// </summary>
    [Test]
    [Arguments("1.5")]
    [Arguments("-5")]
    [Arguments("99999999999")]
    public async Task Forbidden_WithAWaitThatCannotBeRead_IsARateLimitAndNoRefusedCredential(string wait, CancellationToken cancellationToken)
    {
        // Arrange
        var policy = new OriginPolicy(_ => ProviderCredential.Installation("GitHub", "installation-team"));
        using var api = new RecordingApi((_, _) =>
        {
            HttpResponseMessage response = Forbidden(new StringContent("{}", Encoding.UTF8, "application/json"));
            response.Headers.TryAddWithoutValidation("Retry-After", wait);
            return response;
        });
        using var transport = new GitHubTransport(api, TimeProvider.System);
        var connector = GitHubConnector.Create(transport, policy);

        // Act
        PullRequestAccessException? failure = await Assert.That(() =>
            connector.PullRequests.GetAsync(Origin, GitHubTestApi.Identity(), cancellationToken)).ThrowsExactly<PullRequestAccessException>();

        // Assert
        await Assert.That(failure!.Kind).IsEqualTo(PullRequestFailureKind.RateLimit);
        await Assert.That(failure.Message).Contains("60 seconds", StringComparison.Ordinal);
        await Assert.That(api.Sent).HasSingleItem();
        await Assert.That(policy.Refusals).IsEmpty();
    }

    /// <summary>
    /// Reports a throttled write as a rate limit that was not applied, and a refused write whose answer breaks
    /// off as the refusal its status states, never as a write that may have completed.
    /// </summary>
    [Test]
    [Arguments(false, PullRequestFailureKind.RateLimit, 0)]
    [Arguments(true, PullRequestFailureKind.Permission, 1)]
    public async Task ForbiddenWrite_IsClassifiedFromItsMessage_AndFromItsStatusWhenTheBodyBreaksOff(bool breaksOff,
        PullRequestFailureKind kind, int refusals, CancellationToken cancellationToken)
    {
        var policy = new OriginPolicy(_ => ProviderCredential.Installation("GitHub", "installation-team"));
        using var api = new RecordingApi((path, _) => path == "/repos/team/repo/pulls/42"
            ? GitHubTestApi.Pull()
            : Forbidden(breaksOff
                ? new ScriptedContent(_ => throw new IOException("Body read aborted."))
                : new StringContent(JsonSerializer.Serialize(new { message = SecondaryLimit }), Encoding.UTF8, "application/json")));
        using var transport = new GitHubTransport(api, TimeProvider.System);
        IPullRequestCommentService comments = GitHubConnector.Create(transport, policy).Comments;

        PullRequestAccessException? failure = await Assert.That(() =>
            comments.PostAsync(Origin, GitHubTestApi.Identity(), "Body", null, cancellationToken)).ThrowsExactly<PullRequestAccessException>();

        await Assert.That(failure!.Kind).IsEqualTo(kind);
        await Assert.That(failure.WriteMayHaveCompleted).IsFalse();
        await Assert.That(api.Sent.Count(sent => sent.Method == HttpMethod.Post)).IsEqualTo(1);
        await Assert.That(policy.Refusals.Length).IsEqualTo(refusals);
    }

    /// <summary>
    /// Fails a call in the words of its policy when the policy issues no credential, and sends nothing.
    /// </summary>
    [Test]
    [Arguments(true, PullRequestFailureKind.Unavailable)]
    [Arguments(false, PullRequestFailureKind.MissingCredentials)]
    public async Task Policy_ThatIssuesNoCredential_FailsTheCallWithoutSending(bool transient, PullRequestFailureKind kind,
        CancellationToken cancellationToken)
    {
        const string report = "This repository has no connection to read with.";
        var policy = new OriginPolicy(_ => throw (transient
            ? WorkspaceProviderException.Unavailable(report, new InvalidOperationException("host-detail"))
            : WorkspaceProviderException.NotFound(report)));
        using var api = new RecordingApi((_, _) => Array.Empty<object>());
        using var transport = new GitHubTransport(api, TimeProvider.System);
        var connector = GitHubConnector.Create(transport, policy);

        PullRequestAccessException? failure = await Assert.That(() =>
            connector.PullRequests.ListActiveAsync(Origin, cancellationToken)).ThrowsExactly<PullRequestAccessException>();

        await Assert.That(failure!.Kind).IsEqualTo(kind);
        await Assert.That(failure.Message).IsEqualTo(report);
        await Assert.That(failure.ToString()).DoesNotContain("host-detail", StringComparison.Ordinal);
        await Assert.That(api.Sent).IsEmpty();
    }

    /// <summary>
    /// Fails a call with the kind that fits the reason its policy states and with the words of the policy, and
    /// sends nothing. The policy knows of the refusal, so it is not told of one.
    /// </summary>
    [Test]
    [Arguments(WorkspaceProviderUnavailableReason.CredentialRefused, PullRequestFailureKind.Authentication)]
    [Arguments(WorkspaceProviderUnavailableReason.PermissionDenied, PullRequestFailureKind.Permission)]
    [Arguments(WorkspaceProviderUnavailableReason.RateLimited, PullRequestFailureKind.RateLimit)]
    [Arguments(WorkspaceProviderUnavailableReason.Outage, PullRequestFailureKind.Unavailable)]
    [Arguments(WorkspaceProviderUnavailableReason.ResponseTooLarge, PullRequestFailureKind.Unavailable)]
    [Arguments(WorkspaceProviderUnavailableReason.RepositoryDisabled, PullRequestFailureKind.Unavailable)]
    [Arguments(WorkspaceProviderUnavailableReason.Unspecified, PullRequestFailureKind.Unavailable)]
    public async Task Policy_ThatStatesAReason_FailsTheCallWithTheFittingKind(WorkspaceProviderUnavailableReason reason,
        PullRequestFailureKind kind, CancellationToken cancellationToken)
    {
        // Arrange
        const string report = "No token can be issued for this repository now.";
        var policy = new OriginPolicy(_ => throw (reason switch
        {
            WorkspaceProviderUnavailableReason.CredentialRefused => WorkspaceProviderException.CredentialRefused(report),
            WorkspaceProviderUnavailableReason.PermissionDenied => WorkspaceProviderException.PermissionDenied(report),
            WorkspaceProviderUnavailableReason.RateLimited => WorkspaceProviderException.RateLimited(report, TimeSpan.FromSeconds(75)),
            WorkspaceProviderUnavailableReason.Outage => WorkspaceProviderException.Outage(report, TimeSpan.FromSeconds(30)),
            WorkspaceProviderUnavailableReason.ResponseTooLarge => WorkspaceProviderException.ResponseTooLarge(report),
            WorkspaceProviderUnavailableReason.RepositoryDisabled => WorkspaceProviderException.RepositoryDisabled(report),
            _ => WorkspaceProviderException.Unavailable(report)
        }));
        using var api = new RecordingApi((_, _) => Array.Empty<object>());
        using var transport = new GitHubTransport(api, TimeProvider.System);
        var connector = GitHubConnector.Create(transport, policy);

        // Act
        PullRequestAccessException? failure = await Assert.That(() =>
            connector.PullRequests.ListActiveAsync(Origin, cancellationToken)).ThrowsExactly<PullRequestAccessException>();

        // Assert
        await Assert.That(failure!.Kind).IsEqualTo(kind);
        await Assert.That(failure.Message).IsEqualTo(report);
        await Assert.That(failure.WriteMayHaveCompleted).IsFalse();
        await Assert.That(api.Sent).IsEmpty();
        await Assert.That(policy.Refusals).IsEmpty();
    }

    /// <summary>
    /// Sends no call with a credential that cannot authenticate it: no token, another provider, a refused token.
    /// </summary>
    [Test]
    [Arguments("anonymous")]
    [Arguments("other-provider")]
    [Arguments("refused-token")]
    public async Task Credential_ThatCannotAuthenticateACall_IsNeverSent(string issued, CancellationToken cancellationToken)
    {
        var policy = new OriginPolicy(_ => issued switch
        {
            "anonymous" => ProviderCredential.Anonymous("GitHub"),
            "other-provider" => ProviderCredential.Installation("AzureDevOps", "installation-team"),
            _ => ProviderCredential.Installation("GitHub", "line\nbreak")
        });
        using var api = new RecordingApi((_, _) => Array.Empty<object>());
        using var transport = new GitHubTransport(api, TimeProvider.System);
        var connector = GitHubConnector.Create(transport, policy);

        PullRequestAccessException? failure = await Assert.That(() =>
            connector.PullRequests.ListActiveAsync(Origin, cancellationToken)).ThrowsExactly<PullRequestAccessException>();

        await Assert.That(failure!.Kind).IsEqualTo(PullRequestFailureKind.MissingCredentials);
        await Assert.That(api.Sent).IsEmpty();
        await Assert.That(policy.Refusals).IsEmpty();
    }

    /// <summary>
    /// Asks the policy for nothing while the origin of a call is not a GitHub repository.
    /// </summary>
    [Test]
    public async Task Policy_IsNotAskedForAnOriginThatIsRefused(CancellationToken cancellationToken)
    {
        var policy = new OriginPolicy(_ => ProviderCredential.Installation("GitHub", "installation-team"));
        using var api = new RecordingApi((_, _) => Array.Empty<object>());
        using var transport = new GitHubTransport(api, TimeProvider.System);
        var connector = GitHubConnector.Create(transport, policy);

        PullRequestAccessException? failure = await Assert.That(() =>
            connector.PullRequests.ListActiveAsync("https://github.com.example.test/team/repo", cancellationToken))
            .ThrowsExactly<PullRequestAccessException>();

        await Assert.That(failure!.Kind).IsEqualTo(PullRequestFailureKind.Validation);
        await Assert.That(policy.Asked).IsEmpty();
        await Assert.That(api.Sent).IsEmpty();
    }

    /// <summary>
    /// Answers 403 with a quota that is not exhausted and no wait, so only the body can name a throttle.
    /// </summary>
    private static HttpResponseMessage Forbidden(HttpContent body)
    {
        var response = new HttpResponseMessage(HttpStatusCode.Forbidden) { Content = body };
        response.Headers.TryAddWithoutValidation("X-RateLimit-Remaining", "11");
        return response;
    }

    /// <summary>
    /// Stands in for a host that issues a credential per repository, after a wait, and remembers what it was asked.
    /// </summary>
    private sealed class OriginPolicy(Func<ProviderOriginCredentialRequest, ProviderCredential> issue) : IProviderCredentials
    {
        private readonly Lock _gate = new();
        private readonly List<ProviderOriginCredentialRequest> _asked = [];
        private readonly List<ProviderCredential> _refusals = [];

        internal ProviderOriginCredentialRequest[] Asked
        {
            get
            {
                lock (_gate)
                {
                    return _asked.ToArray();
                }
            }
        }

        internal ProviderCredential[] Refusals
        {
            get
            {
                lock (_gate)
                {
                    return _refusals.ToArray();
                }
            }
        }

        public ProviderCredential ForHost(string provider) =>
            throw new InvalidOperationException("A review call asks the policy for its origin.");

        public ProviderCredential ForConnection(WorkspaceProviderConnection connection) =>
            throw new InvalidOperationException("A review call knows no provider connection.");

        public bool IsConfigured(string provider) => true;

        public async ValueTask<ProviderCredential> ForOriginAsync(ProviderOriginCredentialRequest request, CancellationToken cancellationToken)
        {
            await Task.Yield();
            lock (_gate)
            {
                _asked.Add(request);
            }

            return issue(request);
        }

        public void Refused(ProviderCredential credential)
        {
            lock (_gate)
            {
                _refusals.Add(credential);
            }
        }
    }

    /// <summary>
    /// Answers GitHub requests from a delegate and records the method, the path and the token of each request.
    /// </summary>
    private sealed class RecordingApi(Func<string, JsonElement, object?> respond) : HttpMessageHandler
    {
        private readonly Lock _gate = new();
        private readonly List<(HttpMethod Method, string Path, string? Token)> _sent = [];

        internal (HttpMethod Method, string Path, string? Token)[] Sent
        {
            get
            {
                lock (_gate)
                {
                    return _sent.ToArray();
                }
            }
        }

        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            await Assert.That(request.RequestUri!.Host).IsEqualTo("api.github.com");
            JsonElement body = request.Content is null
                ? default
                : JsonElement.Parse(await request.Content.ReadAsStringAsync(cancellationToken));
            string path = request.RequestUri.PathAndQuery;
            lock (_gate)
            {
                _sent.Add((request.Method, path, request.Headers.Authorization?.Parameter));
            }

            object? result = respond(path, body);
            return result as HttpResponseMessage ?? new HttpResponseMessage(HttpStatusCode.OK)
            {
                Content = new StringContent(JsonSerializer.Serialize(result), Encoding.UTF8, "application/json")
            };
        }
    }
}

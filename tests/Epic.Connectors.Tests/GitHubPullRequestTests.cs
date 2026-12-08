using System.Globalization;
using System.Net;
using System.Text.Json;
using System.Text.Json.Nodes;
using Epic.Connectors.GitHub;
using Epic.Reviews.Contracts.PullRequests;
using Epic.Workspace.Contracts;
using Microsoft.Extensions.Time.Testing;

namespace Epic.Connectors.Tests;

/// <summary>
/// Pins GitHub list and detail projection, pagination and failures through a controlled provider transport.
/// </summary>
[Property("Requirement", "github-pull-requests")]
public sealed class GitHubPullRequestTests : IDisposable
{
    private const string Origin = "https://github.com/team/repo.git";
    private const string RulesPlanMessage = "Upgrade to GitHub Pro or make this repository public to enable this feature.";
    private readonly GitHubTestApi _api = new();
    private GitHubTestConnection Sut => _api.Connect();

    public void Dispose() => _api.Dispose();

    /// <summary>
    /// Uses the target pull ref and verified full SHA even when the head repository was a deleted fork.
    /// </summary>
    [Test]
    public async Task Head_ForkPullRequest_UsesTargetPullRefAndExactCommit(CancellationToken cancellationToken)
    {
        string sha = new('A', 40);
        _api.Respond = (path, _) => path == "/repos/team/repo/pulls/42"
            ? GitHubTestApi.Pull(deletedFork: true, headSha: sha)
            : throw new InvalidOperationException("The head read must use only the selected pull request.");
        using GitHubTestConnection connection = Sut;
        var heads = (IPullRequestHeadReader)connection.PullRequests;

        WorkspaceReviewHead head = await heads.ReadHeadAsync(Origin, GitHubTestApi.Identity(), cancellationToken);

        await Assert.That(head.Number).IsEqualTo(42);
        await Assert.That(head.Origin).IsEqualTo(Origin);
        await Assert.That(head.FetchUrl).IsEqualTo(new Uri(Origin));
        await Assert.That(head.RefName).IsEqualTo("refs/pull/42/head");
        await Assert.That(head.Commit.Value).IsEqualTo(sha.ToLowerInvariant());
        await Assert.That(_api.Requests).HasSingleItem();
    }

    /// <summary>
    /// Rejects an abbreviated provider SHA before returning a fetch target.
    /// </summary>
    [Test]
    public async Task Head_InvalidRevision_RefusesToProvideAFetchTarget(CancellationToken cancellationToken)
    {
        _api.Respond = (_, _) => GitHubTestApi.Pull();
        using GitHubTestConnection connection = Sut;
        var heads = (IPullRequestHeadReader)connection.PullRequests;

        PullRequestAccessException? failure = await Assert.That(() => heads.ReadHeadAsync(Origin, GitHubTestApi.Identity(), cancellationToken))
            .ThrowsExactly<PullRequestAccessException>();

        await Assert.That(failure!.Kind).IsEqualTo(PullRequestFailureKind.InvalidResponse);
    }

    /// <summary>
    /// Parses HTTPS, SCP-style and <c>ssh://</c> clone URLs into owner and repository, keeping the owner's
    /// casing.
    /// </summary>
    [Test]
    [Arguments("https://github.com/Team/repo.git")]
    [Arguments("https://user@github.com/Team/repo/")]
    [Arguments("git@github.com:Team/repo.git")]
    [Arguments("ssh://git@github.com/Team/repo.git")]
    [Arguments("ssh://git@github.com:22/Team/repo")]
    public async Task Origin_AcceptsCloneForms(string origin)
    {
        // Arrange

        // Act
        var actual = GitHubRepositoryAddress.TryParse(origin, out GitHubRepositoryAddress? address);

        // Assert
        await Assert.That(actual).IsTrue();
        await Assert.That(address!.Owner).IsEqualTo("Team");
        await Assert.That(address.Repository).IsEqualTo("repo");
        await Assert.That(GitHubConnector.Supports(origin)).IsTrue();
    }

    /// <summary>
    /// Rejects lookalike hosts, extra path, query, fragment, port, encoded separators, other providers and
    /// plain HTTP before the token is read.
    /// </summary>
    [Test]
    [Arguments("https://github.com.evil.test/team/repo")]
    [Arguments("https://github.com/team/repo/pull/42")]
    [Arguments("https://github.com/team/repo?token=secret")]
    [Arguments("https://github.com/team/repo#fragment")]
    [Arguments("https://github.com:8443/team/repo")]
    [Arguments("https://github.com/team/%2Fetc")]
    [Arguments("https://github.com/team/%2e%2e")]
    [Arguments("https://dev.azure.com/team/project/_git/repo")]
    [Arguments("http://github.com/team/repo")]
    [Arguments("")]
    public async Task Origin_RejectsUnsupportedOriginsBeforeCredentials(string origin)
    {
        // Arrange
        using GitHubTestConnection connection = _api.Connect(() => throw new InvalidOperationException("Credentials must remain unread."));
        IPullRequestQueryService service = connection.PullRequests;

        // Act
        var actual = GitHubRepositoryAddress.TryParse(origin, out _);

        // Assert
        await Assert.That(actual).IsFalse();
        await Assert.That(GitHubConnector.Supports(origin)).IsFalse();
        await Assert.That(() => service.ListActiveAsync(origin, CancellationToken.None)).ThrowsExactly<PullRequestAccessException>();
        await Assert.That(_api.Requests).IsEmpty();
    }

    /// <summary>
    /// Follows the provider's next link across pages and keeps identity, fork source, draft flag and UTC dates.
    /// </summary>
    /// <remarks>
    /// The second page arrives on the canonical <c>/repositories/123</c> path, the form GitHub uses in its own
    /// next links.
    /// </remarks>
    [Test]
    public async Task List_ReadsAllPagesNewestFirstAndPreservesProviderIdentity()
    {
        // Arrange
        _api.Respond = (path, _) => path.Contains("/reviews?") ? Array.Empty<object>() : path.EndsWith("page=1", StringComparison.Ordinal)
                ? Enumerable.Range(1, 100).Select(number => GitHubTestApi.Pull(number)).ToArray() : new[] { GitHubTestApi.Pull(101) };
        _api.NextPage = path => path.Contains("state=open") && path.EndsWith("page=1", StringComparison.Ordinal)
                ? "https://api.github.com/repositories/123/pulls?state=open&sort=created&direction=desc&per_page=100&page=2" : null;
        using GitHubTestConnection connection = Sut;

        // Act
        IReadOnlyList<PullRequestPreviewDto> pulls = await connection.PullRequests.ListActiveAsync(Origin, CancellationToken.None);

        // Assert
        await Assert.That(pulls.Count).IsEqualTo(101);
        await Assert.That(pulls[0].Observation.Number).IsEqualTo(101);
        await Assert.That(pulls[0].Observation.Identity).IsEqualTo(GitHubTestApi.Identity(101));
        await Assert.That(pulls[0].Observation.SourceRepository!.Organization).IsEqualTo("https://github.com/forkowner");
        await Assert.That(pulls[0].Observation.SourceRepository!.NativeRepositoryId).IsEqualTo("456");
        await Assert.That(pulls[0].Observation.SourceRefName).IsEqualTo("refs/heads/topic");
        await Assert.That(pulls[0].Observation.IsDraft).IsTrue();
        await Assert.That(pulls[0].Description).IsEqualTo("Provider description");
        await Assert.That(pulls[0].Observation.CreatedAtUtc!.Value.Offset).IsEqualTo(TimeSpan.Zero);
        await Assert.That(_api.Requests.Count(request => request.Path.Contains("state=open"))).IsEqualTo(2);
        await Assert.That(_api.Requests).Contains(request => request.Path.StartsWith("/repositories/123/pulls?", StringComparison.Ordinal));
    }

    /// <summary>
    /// Reads the reviews of several open pull requests at the same time and still returns them newest first.
    /// </summary>
    /// <remarks>
    /// No reviews request is answered until three have arrived, so a reader that asks one by one cannot finish.
    /// </remarks>
    [Test]
    public async Task List_ReadsReviewsOfSeveralPullRequestsAtTheSameTime()
    {
        // Arrange
        var waiting = 0;
        var allArrived = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        _api.Respond = (path, _) => path.Contains("/reviews?", StringComparison.Ordinal)
                ? Array.Empty<object>()
                : new[] { GitHubTestApi.Pull(1), GitHubTestApi.Pull(2), GitHubTestApi.Pull(3) };
        _api.Hold = async (path, signal) =>
            {
                if (!path.Contains("/reviews?", StringComparison.Ordinal))
                {
                    return;
                }

                if (Interlocked.Increment(ref waiting) == 3)
                {
                    allArrived.SetResult();
                }

                await allArrived.Task.WaitAsync(signal);
            };
        using GitHubTestConnection connection = Sut;

        // Act
        IReadOnlyList<PullRequestPreviewDto> pulls = await connection.PullRequests
            .ListActiveAsync(Origin, CancellationToken.None).WaitAsync(TimeSpan.FromSeconds(10));

        // Assert
        await Assert.That(pulls.Select(pull => pull.Observation.Number)).IsEquivalentTo(new long?[] { 3, 2, 1 }, CollectionOrdering.Matching);
        await Assert.That(_api.Requests.Count(request => request.Path.Contains("/reviews?", StringComparison.Ordinal))).IsEqualTo(3);
    }

    /// <summary>
    /// Maps open, closed and merged to Active, Abandoned and Completed, with a null source repository for a
    /// deleted fork.
    /// </summary>
    [Test]
    [Arguments("open", null, "Active")]
    [Arguments("closed", null, "Abandoned")]
    [Arguments("closed", "2026-11-02T12:00:00Z", "Completed")]
    public async Task Metadata_ReadsOnlyTheSelectedPullIncludingDeletedForks(string state, string? merged, string expected)
    {
        // Arrange
        _api.Respond = (path, _) => path.Contains("/reviews?") ? Array.Empty<object>() : GitHubTestApi.Pull(state: state, merged: merged, deletedFork: true);
        using GitHubTestConnection connection = Sut;

        // Act
        PullRequestPreviewDto preview = await connection.PullRequests.GetAsync(Origin, GitHubTestApi.Identity(), CancellationToken.None);

        // Assert
        await Assert.That(preview.Observation.Status).IsEqualTo(expected);
        await Assert.That(preview.Observation.SourceRepository).IsNull();
        await Assert.That(preview.Observation.ClosedAtUtc is not null).IsEqualTo(state == "closed");
        await Assert.That(_api.Requests.First().Path).IsEqualTo("/repos/team/repo/pulls/42");
        await Assert.That(_api.Requests.Count).IsEqualTo(2);
    }

    /// <summary>
    /// Rejects a missing, non-positive, overflowing or non-numeric reference before the token is read.
    /// </summary>
    [Test]
    [Arguments("number:0")]
    [Arguments("number:-1")]
    [Arguments("number:2147483648")]
    [Arguments("external:42")]
    [Arguments(null)]
    public async Task Metadata_RejectsInvalidLocatorsBeforeCredentials(string? reference)
    {
        // Arrange
        using GitHubTestConnection connection = _api.Connect(() => throw new InvalidOperationException("No credentials expected."));
        IPullRequestQueryService service = connection.PullRequests;
        PullRequestLocatorDto identity = GitHubTestApi.Identity() with { Reference = reference! };

        // Act
        Func<Task> act = () => service.GetAsync(Origin, identity, CancellationToken.None);

        // Assert
        await Assert.That(act).ThrowsExactly<PullRequestAccessException>();
        await Assert.That(() => service.GetDetailsAsync(Origin, identity, CancellationToken.None)).ThrowsExactly<PullRequestAccessException>();
        await Assert.That(_api.Requests).IsEmpty();
    }

    /// <summary>
    /// Rejects an identity from another provider without a request, and one from another repository after the
    /// first read.
    /// </summary>
    [Test]
    public async Task Metadata_RejectsAnotherProviderBeforeCredentialsAndAnotherRepositoryBeforeDetails()
    {
        // Arrange
        _api.Respond = (_, _) => GitHubTestApi.Pull();
        using GitHubTestConnection connection = Sut;
        IPullRequestQueryService service = connection.PullRequests;

        // Act
        Func<Task> act = () => service.GetAsync(Origin,
            GitHubTestApi.Identity() with { Repository = new("ado", "team", "123") }, CancellationToken.None);

        // Assert
        await Assert.That(act).ThrowsExactly<PullRequestAccessException>();
        await Assert.That(_api.Requests).IsEmpty();
        await Assert.That(() => service.GetDetailsAsync(Origin, GitHubTestApi.Identity(repository: 999), CancellationToken.None)).ThrowsExactly<PullRequestAccessException>();
        await Assert.That(_api.Requests).HasSingleItem();
    }

    /// <summary>
    /// Rejects a pull request whose web address is relative or outside github.com as malformed provider data.
    /// </summary>
    [Test]
    [Arguments("pull/42")]
    [Arguments("http://github.com/team/repo/pull/42")]
    [Arguments("https://github.example/team/repo/pull/42")]
    public async Task Metadata_RejectsAPullRequestWithAnUntrustedWebAddress(string webAddress)
    {
        // Arrange
        _api.Respond = (_, _) =>
            {
                JsonNode pull = JsonSerializer.SerializeToNode(GitHubTestApi.Pull())!;
                pull["html_url"] = webAddress;
                return pull;
            };
        using GitHubTestConnection connection = Sut;

        // Act
        Func<Task> act = () =>
            connection.PullRequests.GetAsync(Origin, GitHubTestApi.Identity(), CancellationToken.None);

        // Assert
        PullRequestAccessException error = (await Assert.That(act).ThrowsExactly<PullRequestAccessException>())!;

        await Assert.That(error.Kind).IsEqualTo(PullRequestFailureKind.InvalidResponse);
    }

    /// <summary>
    /// Combines commits, files, review votes, required checks and thread counts into one evidence record, with
    /// and without a second GraphQL page.
    /// </summary>
    [Test]
    [Arguments(false, 1, 0, 5)]
    [Arguments(true, 1, 1, 8)]
    public async Task Details_CombinesCommitsFilesVotesPoliciesAndPagedConversations(bool paginate, int active, int resolved, int comments)
    {
        // Arrange
        _api.Respond = (path, body) => GitHubTestApi.Detail(path, body, paginate);
        using GitHubTestConnection connection = Sut;

        // Act
        PullRequestDetailsDto result = await connection.PullRequests.GetDetailsAsync(Origin, GitHubTestApi.Identity(), CancellationToken.None);

        // Assert
        await Assert.That(result.Observation.Identity).IsEqualTo(GitHubTestApi.Identity());
        PullRequestEvidenceDto evidence = result.Evidence;
        await Assert.That((evidence.Commits.Single()).Id).IsEqualTo("commit");
        PullRequestChangeDto change = await Assert.That(evidence.Changes).HasSingleItem();
        await Assert.That(change.Path).IsEqualTo("new.cs");
        await Assert.That(change.ChangeType).IsEqualTo("Rename");
        await Assert.That(change.AddedLines).IsNull();
        await Assert.That(change.ModifiedLines).IsNull();
        await Assert.That(change.RemovedLines).IsNull();
        await Assert.That(change.OriginalPath).IsEqualTo("old.cs");
        await Assert.That(change.WebUrl).IsEqualTo("https://github.com/team/repo/blob/head/new.cs");
        await Assert.That((evidence.Reviewers.Where(reviewer => reviewer.DisplayName == "reviewer").Single()).Vote).IsEqualTo(10);
        await Assert.That((evidence.Reviewers.Where(reviewer => reviewer.DisplayName == "changes").Single()).Vote).IsEqualTo(-5);
        await Assert.That((evidence.Reviewers.Where(reviewer => reviewer.DisplayName == "dismissed").Single()).Vote).IsEqualTo(0);
        await Assert.That(evidence.Reviewers).Contains(reviewer => reviewer.DisplayName == "waiting" && reviewer.Vote == 0);
        await Assert.That(evidence.Reviewers).Contains(reviewer => reviewer.DisplayName == "team:maintainers");
        foreach (PullRequestReviewerDto reviewer in evidence.Reviewers)
        {
            await Assert.That(reviewer.IsRequired).IsNull();
        }
        await Assert.That(evidence.RequiredApprovals).IsEqualTo(2);
        await Assert.That(evidence.Policies).Contains(policy => policy.Name == "build" && policy.IsBlocking && policy.Status == "Approved");
        await Assert.That(evidence.Policies).Contains(policy => policy.Name == "missing" && policy.IsBlocking && policy.Status == "Pending");
        await Assert.That(evidence.Policies).Contains(policy => policy.Name == "Required approvals" && policy.Status == "Pending");
        if (paginate)
        {
            await Assert.That(evidence.Policies).Contains(policy => policy.Name == "advisory" && !policy.IsBlocking);
        }

        await Assert.That(evidence.ActiveThreads).IsEqualTo(active);
        await Assert.That(evidence.ResolvedThreads).IsEqualTo(resolved);
        await Assert.That(evidence.CommentCount).IsEqualTo(comments);
        await Assert.That(evidence.MergeStatus).IsEqualTo("Succeeded");
        await Assert.That(_api.Requests.Count(request => request.Path == "/graphql")).IsEqualTo(paginate ? 2 : 1);
    }

    /// <summary>
    /// Follows a next link in the <c>/repositories/{id}</c> form when it stays on the files of the selected
    /// pull request.
    /// </summary>
    [Test]
    public async Task Details_FollowsCanonicalRepositoryIdPaginationForTheSelectedFiles()
    {
        // Arrange
        _api.Respond = (path, body) =>
            {
                JsonNode result = JsonSerializer.SerializeToNode(GitHubTestApi.Detail(path, body))!;
                if (path == "/repos/team/repo/pulls/42")
                {
                    result["changed_files"] = 2;
                }

                if (path.StartsWith("/repositories/123/", StringComparison.Ordinal))
                {
                    result[0]!["filename"] = "second.cs";
                }

                return result;
            };
        _api.NextPage = path => path.StartsWith("/repos/team/repo/pulls/42/files?", StringComparison.Ordinal)
                ? "https://api.github.com/repositories/123/pulls/42/files?per_page=100&page=2" : null;
        using GitHubTestConnection connection = Sut;

        // Act
        PullRequestDetailsDto result = await connection.PullRequests.GetDetailsAsync(Origin, GitHubTestApi.Identity(), CancellationToken.None);

        // Assert
        await Assert.That(result.Evidence.Changes.Select(change => change.Path)).IsEquivalentTo(new[] { "new.cs", "second.cs" }, CollectionOrdering.Matching);
        await Assert.That(_api.Requests).Contains(request => request.Path == "/repositories/123/pulls/42/files?per_page=100&page=2");
    }

    /// <summary>
    /// Reads more than 250 commits through the comparison of base and head, page by page, and fails when the
    /// last commit is not the head.
    /// </summary>
    [Test]
    [Arguments("head", true)]
    [Arguments("other", false)]
    public async Task Details_ReadsLargeCommitListsThroughThePinnedComparison(string lastCommit, bool complete)
    {
        // Arrange
        const string Comparison = "/repos/team/repo/compare/base...ForkOwner%3Ahead";
        _api.Respond = (path, body) =>
            {
                if (path == "/repos/team/repo/pulls/42")
                {
                    JsonNode pull = JsonSerializer.SerializeToNode(GitHubTestApi.Pull())!;
                    pull["commits"] = 251;
                    return pull;
                }

                if (!path.StartsWith(Comparison, StringComparison.Ordinal))
                {
                    return GitHubTestApi.Detail(path, body);
                }

                return new
                {
                    total_commits = 251,
                    merge_base_commit = Commit("merge-base"),
                    commits = path.EndsWith("page=1", StringComparison.Ordinal)
                        ? Enumerable.Range(1, 250).Select(number => Commit("commit-" + number)).ToArray()
                        : new[] { Commit(lastCommit) }
                };
            };
        _api.NextPage = path => path == Comparison + "?per_page=100&page=1"
                ? "https://api.github.com" + Comparison + "?per_page=100&page=2" : null;

        // Act
        using GitHubTestConnection connection = Sut;

        // Assert
        if (!complete)
        {
            PullRequestAccessException error = (await Assert.That(() =>
                connection.PullRequests.GetDetailsAsync(Origin, GitHubTestApi.Identity(), CancellationToken.None)).ThrowsExactly<PullRequestAccessException>())!;
            await Assert.That(error.Kind).IsEqualTo(PullRequestFailureKind.IncompleteDetail);
            return;
        }

        PullRequestEvidenceDto evidence = (await connection.PullRequests.GetDetailsAsync(Origin, GitHubTestApi.Identity(), CancellationToken.None)).Evidence;

        await Assert.That(evidence.Commits.Length).IsEqualTo(251);
        await Assert.That(evidence.Commits[^1].Id).IsEqualTo("head");
        await Assert.That(_api.Requests.Count(request => request.Path.StartsWith(Comparison, StringComparison.Ordinal))).IsEqualTo(2);
        await Assert.That(_api.Requests).DoesNotContain(request => request.Path.Contains("/pulls/42/commits", StringComparison.Ordinal));

        static object Commit(string sha) => new { sha, commit = new { author = new { name = "Author" }, message = "Reason" } };
    }

    /// <summary>
    /// Refuses a next link to another repository, pull request, resource, host or scheme, or one with user info
    /// or a fragment, and never requests it.
    /// </summary>
    [Test]
    [Arguments("https://api.github.com/repositories/999/pulls/42/files?per_page=100&page=2")]
    [Arguments("https://api.github.com/repositories/123/pulls/7/files?per_page=100&page=2")]
    [Arguments("https://api.github.com/repositories/123/issues/42/comments?per_page=100&page=2")]
    [Arguments("https://other.example/repositories/123/pulls/42/files?per_page=100&page=2")]
    [Arguments("http://api.github.com/repositories/123/pulls/42/files?per_page=100&page=2")]
    [Arguments("https://user@api.github.com/repositories/123/pulls/42/files?per_page=100&page=2")]
    [Arguments("https://github.com/repositories/123/pulls/42/files?per_page=100&page=2")]
    [Arguments("https://api.github.com/repositories/123/pulls/42/files?per_page=100&page=2#fragment")]
    [Arguments("https://api.github.com/repos/other/repo/pulls/42/files?per_page=100&page=2")]
    public async Task Details_RejectsPaginationOutsideTheVerifiedRepositoryResource(string next)
    {
        // Arrange
        _api.Respond = (path, body) => GitHubTestApi.Detail(path, body);
        _api.NextPage = path => path.Contains("/files?") ? next : null;
        using GitHubTestConnection connection = Sut;

        // Act
        Func<Task> act = () =>
            connection.PullRequests.GetDetailsAsync(Origin, GitHubTestApi.Identity(), CancellationToken.None);

        // Assert
        PullRequestAccessException error = (await Assert.That(act).ThrowsExactly<PullRequestAccessException>())!;

        await Assert.That(error.Kind).IsEqualTo(PullRequestFailureKind.InvalidResponse);
        await Assert.That(_api.Requests).DoesNotContain(request => request.Path.StartsWith("/repositories/", StringComparison.Ordinal));
    }

    /// <summary>
    /// Still loads when repository rules are unavailable on the plan, reports that as a non-blocking policy and
    /// keeps the other requirements.
    /// </summary>
    [Test]
    public async Task Details_LoadsWithoutPlanRestrictedRulesAndPreservesOtherRequirements()
    {
        // Arrange
        _api.Respond = (path, body) => path.Contains("/rules/branches/")
                ? new HttpResponseMessage(HttpStatusCode.Forbidden)
                {
                    Content = new StringContent(JsonSerializer.Serialize(new { message = RulesPlanMessage }))
                }
                : GitHubTestApi.Detail(path, body);
        using GitHubTestConnection connection = Sut;

        // Act
        PullRequestDetailsDto result = await connection.PullRequests.GetDetailsAsync(Origin, GitHubTestApi.Identity(), CancellationToken.None);

        // Assert
        await Assert.That(result.Observation.Identity).IsEqualTo(GitHubTestApi.Identity());
        await Assert.That(result.Evidence.Commits).HasSingleItem();
        await Assert.That(result.Evidence.Changes).HasSingleItem();
        await Assert.That(result.Evidence.Description).IsEqualTo("Provider description");
        await Assert.That(result.Evidence.RequiredApprovals).IsEqualTo(1);
        await Assert.That(result.Evidence.Policies).Contains(policy => policy.Name == "Repository rules"
            && policy.Status == "NotApplicable" && policy.Note == "Not available on this GitHub plan" && !policy.IsBlocking);
        await Assert.That(result.Evidence.Policies).Contains(policy => policy.Name == "missing" && policy.IsBlocking && policy.Status == "Pending");
        await Assert.That(result.Evidence.Policies).Contains(policy => policy.Name == "Required approvals" && policy.IsBlocking && policy.Status == "Pending");
    }

    /// <summary>
    /// Fails on any other rules error with the kind of its status code and keeps the response body out of the
    /// exception.
    /// </summary>
    [Test]
    [Arguments(HttpStatusCode.Forbidden, "{\"message\":\"Resource not accessible by personal access token\"}", PullRequestFailureKind.Permission)]
    [Arguments(HttpStatusCode.Forbidden, "{\"message\":123}", PullRequestFailureKind.Permission)]
    [Arguments(HttpStatusCode.Forbidden, "invalid JSON test-secret", PullRequestFailureKind.Permission)]
    [Arguments(HttpStatusCode.Unauthorized, "{\"message\":\"" + RulesPlanMessage + "\"}", PullRequestFailureKind.Authentication)]
    [Arguments(HttpStatusCode.NotFound, "{\"message\":\"" + RulesPlanMessage + "\"}", PullRequestFailureKind.Unavailable)]
    public async Task Details_RejectsRulesAuthorizationAndUnexpectedErrors(HttpStatusCode status, string body, PullRequestFailureKind kind)
    {
        // Arrange
        _api.Respond = (path, request) => path.Contains("/rules/branches/")
                ? new HttpResponseMessage(status) { Content = new StringContent(body) }
                : GitHubTestApi.Detail(path, request);
        using GitHubTestConnection connection = Sut;

        // Act
        Func<Task> act = () =>
            connection.PullRequests.GetDetailsAsync(Origin, GitHubTestApi.Identity(), CancellationToken.None);

        // Assert
        PullRequestAccessException error = (await Assert.That(act).ThrowsExactly<PullRequestAccessException>())!;

        await Assert.That(error.Kind).IsEqualTo(kind);
        await Assert.That(error.ToString()).DoesNotContain("test-secret");
    }

    /// <summary>
    /// Ignores the plan message on the rules endpoint only, and not when the rate limit is exhausted.
    /// </summary>
    [Test]
    public async Task Details_DoesNotIgnorePlanMessageOnAnotherEndpointOrRateLimit()
    {
        // Arrange
        _api.Respond = (path, request) => path.Contains("/files?")
                ? new HttpResponseMessage(HttpStatusCode.Forbidden)
                {
                    Content = new StringContent(JsonSerializer.Serialize(new { message = RulesPlanMessage }))
                }
                : GitHubTestApi.Detail(path, request);
        using GitHubTestConnection connection = Sut;

        // Act
        IPullRequestQueryService service = connection.PullRequests;

        // Assert
        await Assert.That(((await Assert.That(() =>
            service.GetDetailsAsync(Origin, GitHubTestApi.Identity(), CancellationToken.None)).ThrowsExactly<PullRequestAccessException>())!).Kind).IsEqualTo(PullRequestFailureKind.Permission);

        _api.Respond = (path, request) =>
        {
            if (!path.Contains("/rules/branches/"))
            {
                return GitHubTestApi.Detail(path, request);
            }

            var response = new HttpResponseMessage(HttpStatusCode.Forbidden)
            {
                Content = new StringContent(JsonSerializer.Serialize(new { message = RulesPlanMessage }))
            };
            response.Headers.TryAddWithoutValidation("X-RateLimit-Remaining", "0");
            return response;
        };
        await Assert.That(((await Assert.That(() =>
            service.GetDetailsAsync(Origin, GitHubTestApi.Identity(), CancellationToken.None)).ThrowsExactly<PullRequestAccessException>())!).Kind).IsEqualTo(PullRequestFailureKind.RateLimit);
    }

    /// <summary>
    /// Fails when fewer files arrive than announced, and on GraphQL errors without leaking their text.
    /// </summary>
    [Test]
    public async Task Details_RejectsApiTruncationAndPartialGraphQlErrors()
    {
        // Arrange
        _api.Respond = (path, body) => path.Contains("/files?") ? Array.Empty<object>() : GitHubTestApi.Detail(path, body);
        using GitHubTestConnection connection = Sut;
        IPullRequestQueryService service = connection.PullRequests;

        // Act
        Func<Task> act = () => service.GetDetailsAsync(Origin, GitHubTestApi.Identity(), CancellationToken.None);

        // Assert
        PullRequestAccessException truncated = (await Assert.That(act).ThrowsExactly<PullRequestAccessException>())!;
        await Assert.That(truncated.Message).Contains("incomplete");
        _api.Respond = (path, body) => path == "/graphql" ? new { data = new { }, errors = new[] { new { message = "private token test-secret" } } } : GitHubTestApi.Detail(path, body);
        PullRequestAccessException partial = (await Assert.That(() => service.GetDetailsAsync(Origin, GitHubTestApi.Identity(), CancellationToken.None)).ThrowsExactly<PullRequestAccessException>())!;
        await Assert.That(partial.ToString()).DoesNotContain("test-secret");
    }

    /// <summary>
    /// Derives added, modified and removed lines from the patch only when it accounts for the announced totals.
    /// Otherwise all three stay null.
    /// </summary>
    [Test]
    [Arguments("@@ -1,2 +1,4 @@\n-old1\n-old2\n+new1\n+new2\n+new3\n+new4", 2, 2, 0)]
    [Arguments("@@ -1,2 +1,4 @@\n-old1\n+new1", null, null, null)]
    public async Task Files_CountsReplacementsOnlyWhenPatchTotalsAreComplete(string patch, int? added, int? modified, int? removed)
    {
        // Arrange
        _api.Respond = (path, body) => path.Contains("/files?")
            ? new[] { new { filename = "file.cs", status = "modified", additions = 4, deletions = 2, patch } }
            : GitHubTestApi.Detail(path, body);
        using GitHubTestConnection connection = Sut;

        // Act
        PullRequestEvidenceDto evidence = (await connection.PullRequests.GetDetailsAsync(Origin, GitHubTestApi.Identity(), CancellationToken.None)).Evidence;

        // Assert
        PullRequestChangeDto change = await Assert.That(evidence.Changes).HasSingleItem();
        await Assert.That(change.AddedLines).IsEqualTo(added);
        await Assert.That(change.ModifiedLines).IsEqualTo(modified);
        await Assert.That(change.RemovedLines).IsEqualTo(removed);
    }

    /// <summary>
    /// Counts a removal and an insertion as a replacement only when no unchanged line lies between them, in
    /// every hunk. The marker for a missing final newline does not split a replacement.
    /// </summary>
    [Test]
    [Arguments("@@ -1,3 +1,3 @@\n keep\n-old\n+new\n keep\n@@ -10,1 +10,2 @@\n keep\n+added", 2, 1, 1, 1, 0)]
    [Arguments("@@ -1,1 +1,1 @@\n-old\n\\ No newline at end of file\n+new", 1, 1, 0, 1, 0)]
    [Arguments("@@ -1,3 +1,3 @@\n-old\n keep\n+new", 1, 1, 1, 0, 1)]
    public async Task Files_CountsReplacementsWithinEachRunOfChangedLines(string patch, int additions, int deletions, int added, int modified, int removed)
    {
        // Arrange
        _api.Respond = (path, body) => path.Contains("/files?", StringComparison.Ordinal)
                ? new[] { new { filename = "file.cs", status = "modified", additions, deletions, patch } }
                : GitHubTestApi.Detail(path, body);
        using GitHubTestConnection connection = Sut;

        // Act
        PullRequestEvidenceDto evidence = (await connection.PullRequests.GetDetailsAsync(Origin, GitHubTestApi.Identity(), CancellationToken.None)).Evidence;

        // Assert
        PullRequestChangeDto change = await Assert.That(evidence.Changes).HasSingleItem();
        await Assert.That(change.AddedLines).IsEqualTo(added);
        await Assert.That(change.ModifiedLines).IsEqualTo(modified);
        await Assert.That(change.RemovedLines).IsEqualTo(removed);
    }

    /// <summary>
    /// Leaves the line counts out when a hunk header of the patch cannot be read, even when the changed lines
    /// add up to the announced totals.
    /// </summary>
    [Test]
    public async Task Files_LeavesLineCountsOutWhenAHunkHeaderCannotBeRead()
    {
        // Arrange
        _api.Respond = (path, body) => path.Contains("/files?", StringComparison.Ordinal)
                ? new[] { new { filename = "file.cs", status = "modified", additions = 1, deletions = 0, patch = "@@ malformed @@\n+line" } }
                : GitHubTestApi.Detail(path, body);
        using GitHubTestConnection connection = Sut;

        // Act
        PullRequestEvidenceDto evidence = (await connection.PullRequests.GetDetailsAsync(Origin, GitHubTestApi.Identity(), CancellationToken.None)).Evidence;

        // Assert
        PullRequestChangeDto change = await Assert.That(evidence.Changes).HasSingleItem();
        await Assert.That(change.ChangeType).IsEqualTo("Edit");
        await Assert.That(change.AddedLines).IsNull();
        await Assert.That(change.ModifiedLines).IsNull();
        await Assert.That(change.RemovedLines).IsNull();
    }

    /// <summary>
    /// Maps each file status to its change type. A whole-file change takes its line counts from the announced
    /// totals; any other change without a patch has no line counts.
    /// </summary>
    [Test]
    [Arguments("added", 3, 0, "Add", 3, 0, 0)]
    [Arguments("removed", 0, 2, "Delete", 0, 0, 2)]
    [Arguments("copied", 0, 0, "Copy", null, null, null)]
    [Arguments("modified", 1, 1, "Edit", null, null, null)]
    public async Task Files_MapsStatusToChangeTypeAndCountsWholeFileChanges(string status, int additions, int deletions, string changeType, int? added, int? modified, int? removed)
    {
        // Arrange
        _api.Respond = (path, body) => path.Contains("/files?", StringComparison.Ordinal)
                ? new[] { new { filename = "file.cs", status, additions, deletions } }
                : GitHubTestApi.Detail(path, body);
        using GitHubTestConnection connection = Sut;

        // Act
        PullRequestEvidenceDto evidence = (await connection.PullRequests.GetDetailsAsync(Origin, GitHubTestApi.Identity(), CancellationToken.None)).Evidence;

        // Assert
        PullRequestChangeDto change = await Assert.That(evidence.Changes).HasSingleItem();
        await Assert.That(change.ChangeType).IsEqualTo(changeType);
        await Assert.That(change.AddedLines).IsEqualTo(added);
        await Assert.That(change.ModifiedLines).IsEqualTo(modified);
        await Assert.That(change.RemovedLines).IsEqualTo(removed);
    }

    /// <summary>
    /// Shows the review decision as the status of the approval policy, pending while no decision exists.
    /// </summary>
    [Test]
    [Arguments("APPROVED", "Approved")]
    [Arguments("CHANGES_REQUESTED", "Rejected")]
    [Arguments("REVIEW_REQUIRED", "Pending")]
    [Arguments(null, "Pending")]
    public async Task Details_MapsTheReviewDecisionToTheApprovalPolicy(string? decision, string expected)
    {
        // Arrange
        _api.Respond = (path, body) =>
            {
                JsonNode result = JsonSerializer.SerializeToNode(GitHubTestApi.Detail(path, body))!;
                if (path == "/graphql")
                {
                    result["data"]!["repository"]!["pullRequest"]!["reviewDecision"] = decision;
                }

                return result;
            };
        using GitHubTestConnection connection = Sut;

        PullRequestEvidenceDto evidence = (await connection.PullRequests.GetDetailsAsync(Origin, GitHubTestApi.Identity(), CancellationToken.None)).Evidence;

        // Act
        IEnumerable<PullRequestPolicyDto> actual = evidence.Policies.Where(policy => policy.Name == "Required approvals");

        // Assert
        PullRequestPolicyDto approvals = await Assert.That(actual).HasSingleItem();
        await Assert.That(approvals.IsBlocking).IsTrue();
        await Assert.That(approvals.Status).IsEqualTo(expected);
    }

    /// <summary>
    /// Pages review threads and checks separately. The second request skips the list that is already complete.
    /// </summary>
    [Test]
    [Arguments(true)]
    [Arguments(false)]
    public async Task Details_PaginatesThreadsAndChecksIndependently(bool pageThreads)
    {
        // Arrange
        _api.Respond = (path, body) =>
        {
            if (path != "/graphql")
            {
                return GitHubTestApi.Detail(path, body);
            }

            JsonElement variables = body.GetProperty("variables");
            var second = variables.GetProperty(pageThreads ? "threads" : "checks").ValueKind == JsonValueKind.String;
            JsonNode result = JsonSerializer.SerializeToNode(GitHubTestApi.ReviewPage(second, paginate: true))!;
            JsonNode pull = result["data"]!["repository"]!["pullRequest"]!;
            if (pageThreads)
            {
                pull["commits"]!["nodes"]![0]!["commit"]!["statusCheckRollup"]!["contexts"]!["pageInfo"]!["hasNextPage"] = false;
            }
            else
            {
                pull["reviewThreads"]!["pageInfo"]!["hasNextPage"] = false;
            }


            return result;
        };
        using GitHubTestConnection connection = Sut;
        PullRequestEvidenceDto evidence = (await connection.PullRequests.GetDetailsAsync(Origin, GitHubTestApi.Identity(), CancellationToken.None)).Evidence;

        // Act
        var actual = _api.Requests.Last(request => request.Path == "/graphql").Body.GetProperty("variables").GetProperty(pageThreads ? "readChecks" : "readThreads").GetBoolean();

        // Assert
        await Assert.That(actual).IsFalse();
        await Assert.That(evidence.CommentCount).IsEqualTo(pageThreads ? 8 : 5);
        await Assert.That(_api.Requests.Count(request => request.Path == "/graphql")).IsEqualTo(2);
    }

    /// <summary>
    /// Keeps the review decision and the branch protection of the first page when a later page reports others.
    /// </summary>
    [Test]
    public async Task Details_KeepsReviewDecisionAndProtectionFromTheFirstPage()
    {
        // Arrange
        _api.Respond = (path, body) =>
            {
                if (path != "/graphql" || body.GetProperty("variables").GetProperty("threads").ValueKind != JsonValueKind.String)
                {
                    return GitHubTestApi.Detail(path, body, paginate: true);
                }

                JsonNode result = JsonSerializer.SerializeToNode(GitHubTestApi.ReviewPage(second: true, paginate: true))!;
                JsonNode pull = result["data"]!["repository"]!["pullRequest"]!;
                pull["reviewDecision"] = "APPROVED";
                pull["baseRef"] = null;
                return result;
            };
        using GitHubTestConnection connection = Sut;

        PullRequestEvidenceDto evidence = (await connection.PullRequests.GetDetailsAsync(Origin, GitHubTestApi.Identity(), CancellationToken.None)).Evidence;

        // Act
        var actual = (evidence.Policies.Where(policy => policy.Name == "Required approvals").Single()).Status;

        // Assert
        await Assert.That(actual).IsEqualTo("Pending");
        await Assert.That(evidence.Policies).Contains(policy => policy.Name == "missing" && policy.IsBlocking && policy.Status == "Pending");
    }

    /// <summary>
    /// Fails when the head moves between reads, and when pagination cannot be completed.
    /// </summary>
    [Test]
    public async Task Details_RejectsHeadChangesAndBrokenGraphQlCursors()
    {
        // Arrange
        var changeHead = true;
        _api.Respond = (path, body) =>
        {
            if (path != "/graphql")
            {
                return GitHubTestApi.Detail(path, body);
            }

            JsonNode result = JsonSerializer.SerializeToNode(GitHubTestApi.ReviewPage(paginate: true))!;
            if (changeHead)
            {
                result["data"]!["repository"]!["pullRequest"]!["headRefOid"] = "changed";
            }

            return result;
        };
        using GitHubTestConnection connection = Sut;

        // Act
        IPullRequestQueryService service = connection.PullRequests;

        // Assert
        await Assert.That(((await Assert.That(() => service.GetDetailsAsync(Origin, GitHubTestApi.Identity(), CancellationToken.None)).ThrowsExactly<PullRequestAccessException>())!).Message).Contains("changed");
        changeHead = false;
        await Assert.That(((await Assert.That(() => service.GetDetailsAsync(Origin, GitHubTestApi.Identity(), CancellationToken.None)).ThrowsExactly<PullRequestAccessException>())!).Message).Contains("incomplete");
    }

    /// <summary>
    /// Maps GitHub's merge and check states onto the merge and policy statuses the review screen shows.
    /// </summary>
    [Test]
    [Arguments("dirty", "FAILURE", "Conflicts", "Rejected")]
    [Arguments("blocked", "PENDING", "RejectedByPolicy", "Queued")]
    [Arguments("behind", "IN_PROGRESS", "Queued", "Running")]
    [Arguments("unknown", "NEUTRAL", "NotSet", "Approved")]
    [Arguments("clean", "SKIPPED", "Succeeded", "Approved")]
    public async Task Details_MapsProviderEvaluationStatesToTheReviewScreen(string merge, string check, string expectedMerge, string expectedCheck)
    {
        // Arrange
        _api.Respond = (path, body) =>
        {
            JsonNode result = JsonSerializer.SerializeToNode(GitHubTestApi.Detail(path, body))!;
            if (path == "/repos/team/repo/pulls/42")
            {
                result["mergeable_state"] = merge;
            }

            if (path == "/graphql")
            {
                JsonNode context = result["data"]!["repository"]!["pullRequest"]!["commits"]!["nodes"]![0]!["commit"]!["statusCheckRollup"]!["contexts"]!["nodes"]![0]!;
                context["conclusion"] = null;
                context["state"] = check;
            }
            return result;
        };
        using GitHubTestConnection connection = Sut;

        // Act
        PullRequestEvidenceDto evidence = (await connection.PullRequests.GetDetailsAsync(Origin, GitHubTestApi.Identity(), CancellationToken.None)).Evidence;

        // Assert
        await Assert.That(evidence.MergeStatus).IsEqualTo(expectedMerge);
        await Assert.That((evidence.Policies.Where(policy => policy.Name == "build").Single()).Status).IsEqualTo(expectedCheck);
    }

    /// <summary>
    /// Reports zero counts, no required approvals and no policies for a pull request without comments,
    /// protection or checks.
    /// </summary>
    [Test]
    public async Task Details_PreservesZeroCommentsAndAbsentProtectionAndChecks()
    {
        // Arrange
        _api.Respond = (path, body) =>
        {
            if (path.Contains("/reviews?") || path.Contains("/rules/"))
            {
                return Array.Empty<object>();
            }

            JsonNode result = JsonSerializer.SerializeToNode(GitHubTestApi.Detail(path, body))!;
            if (path == "/graphql")
            {
                JsonNode pull = result["data"]!["repository"]!["pullRequest"]!;
                pull["comments"]!["totalCount"] = 0;
                pull["reviewDecision"] = null;
                pull["reviewThreads"]!["nodes"] = new JsonArray();
                pull["baseRef"] = null;
                pull["commits"]!["nodes"]![0]!["commit"]!["statusCheckRollup"] = null;
            }
            return result;
        };
        using GitHubTestConnection connection = Sut;

        // Act
        PullRequestEvidenceDto evidence = (await connection.PullRequests.GetDetailsAsync(Origin, GitHubTestApi.Identity(), CancellationToken.None)).Evidence;

        // Assert
        await Assert.That(evidence.CommentCount).IsEqualTo(0);
        await Assert.That(evidence.ActiveThreads).IsEqualTo(0);
        await Assert.That(evidence.ResolvedThreads).IsEqualTo(0);
        await Assert.That(evidence.RequiredApprovals).IsNull();
        await Assert.That(evidence.Policies).IsEmpty();
    }

    /// <summary>
    /// Rejects missing review evidence entries instead of treating an incomplete connection as a valid empty result.
    /// </summary>
    [Test]
    [Arguments(true)]
    [Arguments(false)]
    public async Task Details_NullEvidenceConnectionNode_ReportsInvalidResponse(bool threads)
    {
        _api.Respond = (path, body) =>
        {
            JsonNode result = JsonSerializer.SerializeToNode(GitHubTestApi.Detail(path, body))!;
            if (path == "/graphql")
            {
                JsonNode pull = result["data"]!["repository"]!["pullRequest"]!;
                JsonNode connection = threads ? pull["reviewThreads"]!
                    : pull["commits"]!["nodes"]![0]!["commit"]!["statusCheckRollup"]!["contexts"]!;
                connection["nodes"] = new JsonArray { (JsonNode?)null };
            }
            return result;
        };
        using GitHubTestConnection connection = Sut;

        Func<Task> act = () => connection.PullRequests.GetDetailsAsync(Origin, GitHubTestApi.Identity(), CancellationToken.None);

        PullRequestAccessException failure = (await Assert.That(act).ThrowsExactly<PullRequestAccessException>())!;
        await Assert.That(failure.Kind).IsEqualTo(PullRequestFailureKind.InvalidResponse);
        await Assert.That(_api.Requests.Where(request => request.Path == "/graphql")).HasSingleItem();
    }

    /// <summary>
    /// Reports required conversation resolution as a blocking policy, from branch protection or from rules,
    /// pending until the inline thread is resolved.
    /// </summary>
    [Test]
    [Arguments(false, false)]
    [Arguments(false, true)]
    [Arguments(true, false)]
    [Arguments(true, true)]
    public async Task Details_RespectsRequiredInlineResolutionWithoutBlockingOnGeneralDiscussion(bool fromRules, bool resolved)
    {
        // Arrange
        _api.Respond = (path, body) =>
        {
            JsonNode result = JsonSerializer.SerializeToNode(GitHubTestApi.Detail(path, body))!;
            if (path.Contains("/rules/"))
            {
                result[0]!["parameters"]!["required_review_thread_resolution"] = fromRules;
            }

            if (path == "/graphql")
            {
                JsonNode pull = result["data"]!["repository"]!["pullRequest"]!;
                pull["baseRef"]!["branchProtectionRule"]!["requiresConversationResolution"] = !fromRules;
                pull["reviewThreads"]!["nodes"]![0]!["isResolved"] = resolved;
            }
            return result;
        };
        using GitHubTestConnection connection = Sut;
        PullRequestEvidenceDto evidence = (await connection.PullRequests.GetDetailsAsync(Origin, GitHubTestApi.Identity(), CancellationToken.None)).Evidence;

        // Act
        IEnumerable<PullRequestPolicyDto> actual = evidence.Policies.Where(policy => policy.Name == "Required conversation resolution");

        // Assert
        PullRequestPolicyDto policy = await Assert.That(actual).HasSingleItem();
        await Assert.That(policy.IsBlocking).IsTrue();
        await Assert.That(policy.Status).IsEqualTo(resolved ? "Approved" : "Pending");
        await Assert.That(evidence.ActiveThreads).IsEqualTo(resolved ? 0 : 1);
    }

    /// <summary>
    /// Keeps a required check pending when the passing check of that name was reported by another app.
    /// </summary>
    [Test]
    [Arguments(99, true)]
    [Arguments(15, false)]
    public async Task Details_MatchesARequiredCheckToTheAppThatMustReportIt(long reportingApp, bool satisfied)
    {
        // Arrange
        _api.Respond = (path, body) =>
            {
                JsonNode result = JsonSerializer.SerializeToNode(GitHubTestApi.Detail(path, body))!;
                if (path.Contains("/rules/", StringComparison.Ordinal))
                {
                    result[1]!["parameters"]!["required_status_checks"]![0]!["integration_id"] = 99;
                }

                if (path == "/graphql")
                {
                    JsonNode check = result["data"]!["repository"]!["pullRequest"]!["commits"]!["nodes"]![0]!["commit"]!["statusCheckRollup"]!["contexts"]!["nodes"]![0]!;
                    check["checkSuite"] = new JsonObject { ["app"] = new JsonObject { ["databaseId"] = reportingApp } };
                }

                return result;
            };
        using GitHubTestConnection connection = Sut;

        // Act
        PullRequestEvidenceDto evidence = (await connection.PullRequests.GetDetailsAsync(Origin, GitHubTestApi.Identity(), CancellationToken.None)).Evidence;

        // Assert
        await Assert.That(evidence.Policies).Contains(policy => policy.Name == "build" && policy.Status == "Approved" && policy.IsBlocking);
        await Assert.That(evidence.Policies.Any(policy => policy.Name == "build" && policy.Status == "Pending" && policy.IsBlocking)).IsEqualTo(!satisfied);
    }

    /// <summary>
    /// Keeps a required check pending when only an optional check of the same name passed.
    /// </summary>
    [Test]
    public async Task Details_DoesNotTreatAnAdvisoryNamesakeAsAPassedRequiredCheck()
    {
        // Arrange
        _api.Respond = (path, body) =>
        {
            JsonNode result = JsonSerializer.SerializeToNode(GitHubTestApi.Detail(path, body))!;
            if (path == "/graphql")
            {
                result["data"]!["repository"]!["pullRequest"]!["commits"]!["nodes"]![0]!["commit"]!["statusCheckRollup"]!["contexts"]!["nodes"]![0]!["isRequired"] = false;
            }

            return result;
        };
        using GitHubTestConnection connection = Sut;

        // Act
        PullRequestEvidenceDto evidence = (await connection.PullRequests.GetDetailsAsync(Origin, GitHubTestApi.Identity(), CancellationToken.None)).Evidence;

        // Assert
        await Assert.That(evidence.Policies).Contains(policy => policy.Name == "build" && policy.Status == "Approved" && !policy.IsBlocking);
        await Assert.That(evidence.Policies).Contains(policy => policy.Name == "build" && policy.Status == "Pending" && policy.IsBlocking);
    }

    /// <summary>
    /// Fails after a single request on 401, 403, 404, 429 and 301, with the response body kept out of the
    /// exception.
    /// </summary>
    [Test]
    [Arguments(HttpStatusCode.Unauthorized)]
    [Arguments(HttpStatusCode.Forbidden)]
    [Arguments(HttpStatusCode.NotFound)]
    [Arguments(HttpStatusCode.TooManyRequests)]
    [Arguments(HttpStatusCode.MovedPermanently)]
    public async Task Access_SanitizesProviderErrorsAndDoesNotFollowRedirects(HttpStatusCode status)
    {
        // Arrange
        _api.Status = status;
        _api.Respond = (_, _) => new { message = "private test-secret" };
        using GitHubTestConnection connection = Sut;

        // Act
        Func<Task> act = () => connection.PullRequests.ListActiveAsync(Origin, CancellationToken.None);

        // Assert
        PullRequestAccessException error = (await Assert.That(act).ThrowsExactly<PullRequestAccessException>())!;
        await Assert.That(error.ToString()).DoesNotContain("test-secret");
        await Assert.That(_api.Requests).HasSingleItem();
    }

    /// <summary>
    /// Treats a response that arrives from another URI as a host misconfiguration, not as a provider failure.
    /// </summary>
    [Test]
    public async Task ListActiveAsync_TransportFollowedRedirect_ThrowsInvalidOperationException()
    {
        // Arrange
        _api.SendResponse = _ => Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK)
        {
            RequestMessage = new HttpRequestMessage(HttpMethod.Get, "https://other.example/repos/team/repo/pulls"),
            Content = new StringContent("[]")
        });
        using GitHubTestConnection connection = Sut;

        // Act
        Func<Task> act = () =>
            connection.PullRequests.ListActiveAsync(Origin, CancellationToken.None);

        // Assert
        await Assert.That(act).ThrowsExactly<InvalidOperationException>();
    }

    /// <summary>
    /// Fails without a token before any request, with the instruction the host supplied, and honors
    /// cancellation before and during a request.
    /// </summary>
    [Test]
    public async Task Access_RejectsMissingTokenAndPreservesCancellationBeforeAndDuringRequests()
    {
        // Arrange
        using GitHubTestConnection connection = _api.Connect(() => null);
        IPullRequestQueryService service = connection.PullRequests;

        // Act
        Func<Task> act = () => service.ListActiveAsync(Origin, CancellationToken.None);

        // Assert
        PullRequestAccessException missing = (await Assert.That(act).ThrowsExactly<PullRequestAccessException>())!;
        await Assert.That(missing.Kind).IsEqualTo(PullRequestFailureKind.MissingCredentials);
        await Assert.That(missing.Message).IsEqualTo(GitHubTestApi.MissingTokenMessage);
        await Assert.That(() => service.ListActiveAsync(Origin, new CancellationToken(true))).Throws<OperationCanceledException>();
        await Assert.That(_api.Requests).IsEmpty();
        using var pending = new GitHubTestApi { SendResponse = async signal => { await Task.Delay(Timeout.InfiniteTimeSpan, signal); return new(); } };
        using GitHubTestConnection connected = pending.Connect();
        using var cancellation = new CancellationTokenSource();
        Task<IReadOnlyList<PullRequestPreviewDto>> request = connected.PullRequests.ListActiveAsync(Origin, cancellation.Token);
        cancellation.Cancel();
        await Assert.That(() => request).Throws<OperationCanceledException>();
        await Assert.That(pending.Signal.IsCancellationRequested).IsTrue();
    }

    /// <summary>
    /// Keeps exception and body text out of the failure for a network error, a timeout and malformed JSON.
    /// </summary>
    [Test]
    [Arguments("network")]
    [Arguments("timeout")]
    [Arguments("json")]
    public async Task Access_SanitizesNetworkTimeoutAndMalformedJsonFailures(string failure)
    {
        // Arrange
        _api.SendResponse = _ => failure switch
        {
            "network" => throw new HttpRequestException("private test-secret"),
            "timeout" => throw new OperationCanceledException("private test-secret"),
            _ => Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK) { Content = new StringContent("invalid JSON test-secret") })
        };
        using GitHubTestConnection connection = Sut;

        // Act
        Func<Task> act = () => connection.PullRequests.ListActiveAsync(Origin, CancellationToken.None);

        // Assert
        PullRequestAccessException error = (await Assert.That(act).ThrowsExactly<PullRequestAccessException>())!;
        await Assert.That(error.ToString()).DoesNotContain("test-secret");
    }

    /// <summary>
    /// Refuses a token with a line break or a non-ASCII character as a credentials problem, before any request
    /// and without repeating the token.
    /// </summary>
    [Test]
    [Arguments("test-secret\n")]
    [Arguments("test-secret\r\n")]
    [Arguments("test-sécret")]
    public async Task Access_RejectsATokenThatCannotBeSentBeforeAnyRequest(string token)
    {
        // Arrange
        using GitHubTestConnection connection = _api.Connect(() => token);

        // Act
        Func<Task> act = () =>
            connection.PullRequests.ListActiveAsync(Origin, CancellationToken.None);

        // Assert
        PullRequestAccessException error = (await Assert.That(act).ThrowsExactly<PullRequestAccessException>())!;

        await Assert.That(error.Kind).IsEqualTo(PullRequestFailureKind.MissingCredentials);
        await Assert.That(error.ToString()).DoesNotContain(token.Trim(), StringComparison.Ordinal);
        await Assert.That(_api.Requests).IsEmpty();
    }

    /// <summary>
    /// Gives up with an unavailable failure when the response body stops arriving, after the client's timeout
    /// and without a caller cancellation.
    /// </summary>
    [Test]
    public async Task Access_FailsAsUnavailableWhenTheResponseBodyStalls()
    {
        // Arrange
        _api.Respond = (_, _) => new HttpResponseMessage(HttpStatusCode.OK)
        {
            Content = new ScriptedContent(_ => Task.FromResult<Stream>(new StalledStream()))
        };
        var clock = new FakeTimeProvider();
        using GitHubTestConnection connection = _api.Connect(clock: clock);

        // Act
        Task<IReadOnlyList<PullRequestPreviewDto>> request = connection.PullRequests.ListActiveAsync(Origin, CancellationToken.None);
        clock.Advance(TimeSpan.FromSeconds(100));
        Func<Task> act = () => request.WaitAsync(TimeSpan.FromSeconds(10));

        // Assert
        PullRequestAccessException error = (await Assert.That(act).ThrowsExactly<PullRequestAccessException>())!;

        await Assert.That(error.Kind).IsEqualTo(PullRequestFailureKind.Unavailable);
        await Assert.That(_api.Requests).HasSingleItem();
    }

    /// <summary>
    /// Releases a failed response even when its error body cannot be read.
    /// </summary>
    [Test]
    public async Task Access_DisposesAFailedResponseWhoseBodyCannotBeRead()
    {
        // Arrange
        using var body = new ScriptedContent(_ => throw new OperationCanceledException("Body read aborted."));
        _api.Respond = (path, request) => path.Contains("/rules/branches/", StringComparison.Ordinal)
                ? new HttpResponseMessage(HttpStatusCode.Forbidden) { Content = body }
                : GitHubTestApi.Detail(path, request);
        using GitHubTestConnection connection = Sut;

        // Act
        Func<Task> act = () =>
            connection.PullRequests.GetDetailsAsync(Origin, GitHubTestApi.Identity(), CancellationToken.None);

        // Assert
        PullRequestAccessException error = (await Assert.That(act).ThrowsExactly<PullRequestAccessException>())!;

        await Assert.That(error.Kind).IsEqualTo(PullRequestFailureKind.Unavailable);
        await Assert.That(body.Disposed).IsTrue();
    }

    /// <summary>
    /// Reads the repository rules again when the body of their answer breaks off, whether that answer holds
    /// the rules or the refusal of the plan.
    /// </summary>
    [Test]
    [Property("Requirement", "provider-replay-and-deadlines")]
    [Arguments(HttpStatusCode.OK)]
    [Arguments(HttpStatusCode.Forbidden)]
    public async Task Access_ReadsTheRulesAgainWhenTheBodyOfTheirAnswerBreaksOff(HttpStatusCode status)
    {
        // Arrange
        int answers = 0;
        _api.Respond = (path, request) =>
        {
            if (!path.Contains("/rules/branches/", StringComparison.Ordinal))
            {
                return GitHubTestApi.Detail(path, request);
            }

            if (Interlocked.Increment(ref answers) == 1)
            {
                return new HttpResponseMessage(status) { Content = new ScriptedContent(_ => throw new IOException("Body read aborted.")) };
            }

            return status == HttpStatusCode.OK
                ? GitHubTestApi.Detail(path, request)
                : new HttpResponseMessage(status) { Content = new StringContent(JsonSerializer.Serialize(new { message = RulesPlanMessage })) };
        };
        using GitHubTestConnection connection = Sut;

        // Act
        PullRequestDetailsDto result = await connection.PullRequests.GetDetailsAsync(Origin, GitHubTestApi.Identity(), CancellationToken.None);

        // Assert
        await Assert.That(result.Observation.Identity).IsEqualTo(GitHubTestApi.Identity());
        await Assert.That(Volatile.Read(ref answers)).IsEqualTo(2);
    }

    /// <summary>
    /// Keeps to the wait that GitHub asks for when the rules read is throttled or briefly unavailable and the
    /// body of that answer cannot be read: the refusal is reported and the request does not go out again.
    /// </summary>
    [Test]
    [Property("Requirement", "provider-replay-and-deadlines")]
    [Arguments(HttpStatusCode.TooManyRequests, PullRequestFailureKind.RateLimit)]
    [Arguments(HttpStatusCode.Forbidden, PullRequestFailureKind.RateLimit)]
    [Arguments(HttpStatusCode.ServiceUnavailable, PullRequestFailureKind.Unavailable)]
    public async Task Access_KeepsToTheAdvertisedWaitOfARulesReadWhoseBodyBreaksOff(HttpStatusCode status, PullRequestFailureKind kind)
    {
        // Arrange
        int answers = 0;
        _api.Respond = (path, request) =>
        {
            if (!path.Contains("/rules/branches/", StringComparison.Ordinal))
            {
                return GitHubTestApi.Detail(path, request);
            }

            Interlocked.Increment(ref answers);
            var response = new HttpResponseMessage(status) { Content = new ScriptedContent(_ => throw new IOException("Body read aborted.")) };
            response.Headers.TryAddWithoutValidation("Retry-After", "30");
            return response;
        };
        using GitHubTestConnection connection = Sut;

        // Act
        Func<Task> act = () =>
            connection.PullRequests.GetDetailsAsync(Origin, GitHubTestApi.Identity(), CancellationToken.None);

        // Assert
        PullRequestAccessException error = (await Assert.That(act).ThrowsExactly<PullRequestAccessException>())!;

        await Assert.That(error.Kind).IsEqualTo(kind);
        await Assert.That(error.Message).Contains("30 seconds", StringComparison.Ordinal);
        await Assert.That(Volatile.Read(ref answers)).IsEqualTo(1);
    }

    /// <summary>
    /// Repeats a read once after a gateway fault or a lost connection and then returns its result.
    /// </summary>
    [Test]
    [Arguments(HttpStatusCode.BadGateway)]
    [Arguments(HttpStatusCode.ServiceUnavailable)]
    [Arguments(HttpStatusCode.GatewayTimeout)]
    [Arguments(null)]
    public async Task Access_RepeatsAReadAfterATransientFailure(HttpStatusCode? fault)
    {
        // Arrange
        var attempts = 0;
        _api.Respond = (_, _) =>
        {
            if (Interlocked.Increment(ref attempts) > 1)
            {
                return Array.Empty<object>();
            }

            return fault is { } status ? new HttpResponseMessage(status) : throw new HttpRequestException("Connection lost.");
        };
        using GitHubTestConnection connection = Sut;

        // Act
        IReadOnlyList<PullRequestPreviewDto> pulls = await connection.PullRequests.ListActiveAsync(Origin, CancellationToken.None);

        // Assert
        await Assert.That(pulls).IsEmpty();
        await Assert.That(_api.Requests.Count).IsEqualTo(2);
    }

    /// <summary>
    /// Stops after two repeats of a read that keeps failing, and does not wait out a long <c>Retry-After</c>.
    /// </summary>
    [Test]
    [Arguments(null, 3)]
    [Arguments("120", 1)]
    public async Task Access_StopsRepeatingAReadThatKeepsFailing(string? retryAfter, int requests)
    {
        // Arrange
        _api.Respond = (_, _) =>
            {
                var response = new HttpResponseMessage(HttpStatusCode.ServiceUnavailable);
                if (retryAfter is not null)
                {
                    response.Headers.TryAddWithoutValidation("Retry-After", retryAfter);
                }

                return response;
            };
        using GitHubTestConnection connection = Sut;

        // Act
        Func<Task> act = () =>
            connection.PullRequests.ListActiveAsync(Origin, CancellationToken.None);

        // Assert
        PullRequestAccessException error = (await Assert.That(act).ThrowsExactly<PullRequestAccessException>())!;

        await Assert.That(error.Kind).IsEqualTo(PullRequestFailureKind.Unavailable);
        await Assert.That(_api.Requests.Count).IsEqualTo(requests);
    }

    /// <summary>
    /// Tells how long to wait when GitHub rate limits a request, from <c>Retry-After</c> or from the reset time,
    /// and preserves the refusal when the read reaches its attempt limit.
    /// </summary>
    [Test]
    [Arguments(HttpStatusCode.TooManyRequests, true, "30 seconds")]
    [Arguments(HttpStatusCode.Forbidden, false, "60 minutes")]
    public async Task Access_ReportsHowLongToWaitWhenRateLimited(HttpStatusCode status, bool retryAfter, string expected)
    {
        // Arrange
        _api.Respond = (_, _) =>
            {
                var response = new HttpResponseMessage(status);
                if (retryAfter)
                {
                    response.Headers.TryAddWithoutValidation("Retry-After", "30");
                }
                else
                {
                    response.Headers.TryAddWithoutValidation("X-RateLimit-Remaining", "0");
                    response.Headers.TryAddWithoutValidation("X-RateLimit-Reset",
                        DateTimeOffset.UtcNow.AddHours(1).ToUnixTimeSeconds().ToString(CultureInfo.InvariantCulture));
                }

                return response;
            };
        using GitHubTestConnection connection = Sut;

        // Act
        Func<Task> act = () =>
            connection.PullRequests.ListActiveAsync(Origin, CancellationToken.None);

        // Assert
        PullRequestAccessException error = (await Assert.That(act).ThrowsExactly<PullRequestAccessException>())!;

        await Assert.That(error.Kind).IsEqualTo(PullRequestFailureKind.RateLimit);
        await Assert.That(error.Message).Contains(expected, StringComparison.Ordinal);
        await Assert.That(_api.Requests).HasSingleItem();
    }
}

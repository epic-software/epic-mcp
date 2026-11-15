using System.Globalization;
using System.Net;
using System.Text.Json;
using System.Text.Json.Nodes;
using Epic.Connectors.GitHub;
using Epic.Reviews.Contracts.PullRequests;
using Xunit;

namespace Epic.Connectors.Tests;

/// <summary>
/// Pins the GitHub read path: origin parsing, list and detail projection, pagination trust and failure
/// reporting.
/// </summary>
[Trait("Requirement", "github-pull-requests")]
public sealed class GitHubPullRequestTests
{
    private const string Origin = "https://github.com/team/repo.git";
    private const string RulesPlanMessage = "Upgrade to GitHub Pro or make this repository public to enable this feature.";

    /// <summary>
    /// Parses HTTPS, SCP-style and <c>ssh://</c> clone URLs into owner and repository, keeping the owner's
    /// casing.
    /// </summary>
    [Theory]
    [InlineData("https://github.com/Team/repo.git")]
    [InlineData("https://user@github.com/Team/repo/")]
    [InlineData("git@github.com:Team/repo.git")]
    [InlineData("ssh://git@github.com/Team/repo.git")]
    [InlineData("ssh://git@github.com:22/Team/repo")]
    public void Origin_AcceptsCloneForms(string origin)
    {
        Assert.True(GitHubRepositoryAddress.TryParse(origin, out GitHubRepositoryAddress? address));
        Assert.Equal("Team", address.Owner);
        Assert.Equal("repo", address.Repository);
        Assert.True(GitHubConnector.Supports(origin));
    }

    /// <summary>
    /// Rejects lookalike hosts, extra path, query, fragment, port, encoded separators, other providers and
    /// plain HTTP before the token is read.
    /// </summary>
    [Theory]
    [InlineData("https://github.com.evil.test/team/repo")]
    [InlineData("https://github.com/team/repo/pull/42")]
    [InlineData("https://github.com/team/repo?token=secret")]
    [InlineData("https://github.com/team/repo#fragment")]
    [InlineData("https://github.com:8443/team/repo")]
    [InlineData("https://github.com/team/%2Fetc")]
    [InlineData("https://github.com/team/%2e%2e")]
    [InlineData("https://dev.azure.com/team/project/_git/repo")]
    [InlineData("http://github.com/team/repo")]
    [InlineData("")]
    public async Task Origin_RejectsUnsupportedOriginsBeforeCredentials(string origin)
    {
        using var api = new GitHubTestApi();
        using GitHubTestConnection connection = api.Connect(() => throw new InvalidOperationException("Credentials must remain unread."));
        IPullRequestQueryService service = connection.PullRequests;
        Assert.False(GitHubRepositoryAddress.TryParse(origin, out _));
        Assert.False(GitHubConnector.Supports(origin));
        await Assert.ThrowsAsync<PullRequestAccessException>(() => service.ListActiveAsync(origin, CancellationToken.None));
        Assert.Empty(api.Requests);
    }

    /// <summary>
    /// Follows the provider's next link across pages and keeps identity, fork source, draft flag and UTC dates.
    /// </summary>
    /// <remarks>
    /// The second page arrives on the canonical <c>/repositories/123</c> path, the form GitHub uses in its own
    /// next links.
    /// </remarks>
    [Fact]
    public async Task List_ReadsAllPagesNewestFirstAndPreservesProviderIdentity()
    {
        using var api = new GitHubTestApi
        {
            Respond = (path, _) => path.Contains("/reviews?") ? Array.Empty<object>() : path.EndsWith("page=1", StringComparison.Ordinal)
                ? Enumerable.Range(1, 100).Select(number => GitHubTestApi.Pull(number)).ToArray() : new[] { GitHubTestApi.Pull(101) },
            NextPage = path => path.Contains("state=open") && path.EndsWith("page=1", StringComparison.Ordinal)
                ? "https://api.github.com/repositories/123/pulls?state=open&sort=created&direction=desc&per_page=100&page=2" : null
        };
        using GitHubTestConnection connection = api.Connect();
        IReadOnlyList<PullRequestPreviewDto> pulls = await connection.PullRequests.ListActiveAsync(Origin, CancellationToken.None);
        Assert.Equal(101, pulls.Count);
        Assert.Equal(101, pulls[0].Observation.Number);
        Assert.Equal(GitHubTestApi.Identity(101), pulls[0].Observation.Identity);
        Assert.Equal("https://github.com/forkowner", pulls[0].Observation.SourceRepository!.Organization);
        Assert.Equal("456", pulls[0].Observation.SourceRepository!.NativeRepositoryId);
        Assert.Equal("refs/heads/topic", pulls[0].Observation.SourceRefName);
        Assert.True(pulls[0].Observation.IsDraft);
        Assert.Equal("Provider description", pulls[0].Description);
        Assert.Equal(TimeSpan.Zero, pulls[0].Observation.CreatedAtUtc!.Value.Offset);
        Assert.Equal(2, api.Requests.Count(request => request.Path.Contains("state=open")));
        Assert.Contains(api.Requests, request => request.Path.StartsWith("/repositories/123/pulls?", StringComparison.Ordinal));
    }

    /// <summary>
    /// Reads the reviews of several open pull requests at the same time and still returns them newest first.
    /// </summary>
    /// <remarks>
    /// No reviews request is answered until three have arrived, so a reader that asks one by one cannot finish.
    /// </remarks>
    [Fact]
    public async Task List_ReadsReviewsOfSeveralPullRequestsAtTheSameTime()
    {
        var waiting = 0;
        var allArrived = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        using var api = new GitHubTestApi
        {
            Respond = (path, _) => path.Contains("/reviews?", StringComparison.Ordinal)
                ? Array.Empty<object>()
                : new[] { GitHubTestApi.Pull(1), GitHubTestApi.Pull(2), GitHubTestApi.Pull(3) },
            Hold = async (path, signal) =>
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
            }
        };
        using GitHubTestConnection connection = api.Connect();

        IReadOnlyList<PullRequestPreviewDto> pulls = await connection.PullRequests
            .ListActiveAsync(Origin, CancellationToken.None).WaitAsync(TimeSpan.FromSeconds(10));

        Assert.Equal(new long?[] { 3, 2, 1 }, pulls.Select(pull => pull.Observation.Number));
        Assert.Equal(3, api.Requests.Count(request => request.Path.Contains("/reviews?", StringComparison.Ordinal)));
    }

    /// <summary>
    /// Maps open, closed and merged to Active, Abandoned and Completed, with a null source repository for a
    /// deleted fork.
    /// </summary>
    [Theory]
    [InlineData("open", null, "Active")]
    [InlineData("closed", null, "Abandoned")]
    [InlineData("closed", "2026-11-02T12:00:00Z", "Completed")]
    public async Task Metadata_ReadsOnlyTheSelectedPullIncludingDeletedForks(string state, string? merged, string expected)
    {
        using var api = new GitHubTestApi { Respond = (path, _) => path.Contains("/reviews?") ? Array.Empty<object>() : GitHubTestApi.Pull(state: state, merged: merged, deletedFork: true) };
        using GitHubTestConnection connection = api.Connect();
        PullRequestPreviewDto preview = await connection.PullRequests.GetAsync(Origin, GitHubTestApi.Identity(), CancellationToken.None);
        Assert.Equal(expected, preview.Observation.Status);
        Assert.Null(preview.Observation.SourceRepository);
        Assert.Equal(state == "closed", preview.Observation.ClosedAtUtc is not null);
        Assert.Equal("/repos/team/repo/pulls/42", api.Requests.First().Path);
        Assert.Equal(2, api.Requests.Count);
    }

    /// <summary>
    /// Rejects a missing, non-positive, overflowing or non-numeric reference before the token is read.
    /// </summary>
    [Theory]
    [InlineData("number:0")]
    [InlineData("number:-1")]
    [InlineData("number:2147483648")]
    [InlineData("external:42")]
    [InlineData(null)]
    public async Task Metadata_RejectsInvalidLocatorsBeforeCredentials(string? reference)
    {
        using var api = new GitHubTestApi();
        using GitHubTestConnection connection = api.Connect(() => throw new InvalidOperationException("No credentials expected."));
        IPullRequestQueryService service = connection.PullRequests;
        PullRequestLocatorDto identity = GitHubTestApi.Identity() with { Reference = reference! };
        await Assert.ThrowsAsync<PullRequestAccessException>(() => service.GetAsync(Origin, identity, CancellationToken.None));
        await Assert.ThrowsAsync<PullRequestAccessException>(() => service.GetDetailsAsync(Origin, identity, CancellationToken.None));
        Assert.Empty(api.Requests);
    }

    /// <summary>
    /// Rejects an identity from another provider without a request, and one from another repository after the
    /// first read.
    /// </summary>
    [Fact]
    public async Task Metadata_RejectsAnotherProviderBeforeCredentialsAndAnotherRepositoryBeforeDetails()
    {
        using var api = new GitHubTestApi { Respond = (_, _) => GitHubTestApi.Pull() };
        using GitHubTestConnection connection = api.Connect();
        IPullRequestQueryService service = connection.PullRequests;
        await Assert.ThrowsAsync<PullRequestAccessException>(() => service.GetAsync(Origin,
            GitHubTestApi.Identity() with { Repository = new("ado", "team", "123") }, CancellationToken.None));
        Assert.Empty(api.Requests);
        await Assert.ThrowsAsync<PullRequestAccessException>(() => service.GetDetailsAsync(Origin, GitHubTestApi.Identity(repository: 999), CancellationToken.None));
        Assert.Single(api.Requests);
    }

    /// <summary>
    /// Rejects a pull request whose web address is relative or outside github.com as malformed provider data.
    /// </summary>
    [Theory]
    [InlineData("pull/42")]
    [InlineData("http://github.com/team/repo/pull/42")]
    [InlineData("https://github.example/team/repo/pull/42")]
    public async Task Metadata_RejectsAPullRequestWithAnUntrustedWebAddress(string webAddress)
    {
        using var api = new GitHubTestApi
        {
            Respond = (_, _) =>
            {
                JsonNode pull = JsonSerializer.SerializeToNode(GitHubTestApi.Pull())!;
                pull["html_url"] = webAddress;
                return pull;
            }
        };
        using GitHubTestConnection connection = api.Connect();

        PullRequestAccessException error = await Assert.ThrowsAsync<PullRequestAccessException>(() =>
            connection.PullRequests.GetAsync(Origin, GitHubTestApi.Identity(), CancellationToken.None));

        Assert.Equal(PullRequestFailureKind.InvalidResponse, error.Kind);
    }

    /// <summary>
    /// Combines commits, files, review votes, required checks and thread counts into one evidence record, with
    /// and without a second GraphQL page.
    /// </summary>
    [Theory]
    [InlineData(false, 1, 0, 5)]
    [InlineData(true, 1, 1, 8)]
    public async Task Details_CombinesCommitsFilesVotesPoliciesAndPagedConversations(bool paginate, int active, int resolved, int comments)
    {
        using var api = new GitHubTestApi { Respond = (path, body) => GitHubTestApi.Detail(path, body, paginate) };
        using GitHubTestConnection connection = api.Connect();
        (PullRequestSnapshotDto Observation, PullRequestEvidenceDto Evidence) result = await connection.PullRequests.GetDetailsAsync(Origin, GitHubTestApi.Identity(), CancellationToken.None);
        Assert.Equal(GitHubTestApi.Identity(), result.Observation.Identity);
        PullRequestEvidenceDto evidence = result.Evidence;
        Assert.Equal("commit", Assert.Single(evidence.Commits).Id);
        PullRequestChangeDto change = Assert.Single(evidence.Changes);
        Assert.Equal("new.cs", change.Path);
        Assert.Equal("Rename", change.ChangeType);
        Assert.Null(change.AddedLines);
        Assert.Null(change.ModifiedLines);
        Assert.Null(change.RemovedLines);
        Assert.Equal("old.cs", change.OriginalPath);
        Assert.Equal("https://github.com/team/repo/blob/head/new.cs", change.WebUrl);
        Assert.Equal(10, Assert.Single(evidence.Reviewers, reviewer => reviewer.DisplayName == "reviewer").Vote);
        Assert.Equal(-5, Assert.Single(evidence.Reviewers, reviewer => reviewer.DisplayName == "changes").Vote);
        Assert.Equal(0, Assert.Single(evidence.Reviewers, reviewer => reviewer.DisplayName == "dismissed").Vote);
        Assert.Contains(evidence.Reviewers, reviewer => reviewer.DisplayName == "waiting" && reviewer.Vote == 0);
        Assert.Contains(evidence.Reviewers, reviewer => reviewer.DisplayName == "team:maintainers");
        Assert.All(evidence.Reviewers, reviewer => Assert.Null(reviewer.IsRequired));
        Assert.Equal(2, evidence.RequiredApprovals);
        Assert.Contains(evidence.Policies, policy => policy.Name == "build" && policy.IsBlocking && policy.Status == "Approved");
        Assert.Contains(evidence.Policies, policy => policy.Name == "missing" && policy.IsBlocking && policy.Status == "Pending");
        Assert.Contains(evidence.Policies, policy => policy.Name == "Required approvals" && policy.Status == "Pending");
        if (paginate)
        {
            Assert.Contains(evidence.Policies, policy => policy.Name == "advisory" && !policy.IsBlocking);
        }

        Assert.Equal(active, evidence.ActiveThreads);
        Assert.Equal(resolved, evidence.ResolvedThreads);
        Assert.Equal(comments, evidence.CommentCount);
        Assert.Equal("Succeeded", evidence.MergeStatus);
        Assert.Equal(paginate ? 2 : 1, api.Requests.Count(request => request.Path == "/graphql"));
    }

    /// <summary>
    /// Follows a next link in the <c>/repositories/{id}</c> form when it stays on the files of the selected
    /// pull request.
    /// </summary>
    [Fact]
    public async Task Details_FollowsCanonicalRepositoryIdPaginationForTheSelectedFiles()
    {
        using var api = new GitHubTestApi
        {
            Respond = (path, body) =>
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
            },
            NextPage = path => path.StartsWith("/repos/team/repo/pulls/42/files?", StringComparison.Ordinal)
                ? "https://api.github.com/repositories/123/pulls/42/files?per_page=100&page=2" : null
        };
        using GitHubTestConnection connection = api.Connect();

        (PullRequestSnapshotDto Observation, PullRequestEvidenceDto Evidence) result = await connection.PullRequests.GetDetailsAsync(Origin, GitHubTestApi.Identity(), CancellationToken.None);

        Assert.Equal(new[] { "new.cs", "second.cs" }, result.Evidence.Changes.Select(change => change.Path));
        Assert.Contains(api.Requests, request => request.Path == "/repositories/123/pulls/42/files?per_page=100&page=2");
    }

    /// <summary>
    /// Reads more than 250 commits through the comparison of base and head, page by page, and fails when the
    /// last commit is not the head.
    /// </summary>
    [Theory]
    [InlineData("head", true)]
    [InlineData("other", false)]
    public async Task Details_ReadsLargeCommitListsThroughThePinnedComparison(string lastCommit, bool complete)
    {
        const string Comparison = "/repos/team/repo/compare/base...ForkOwner%3Ahead";
        using var api = new GitHubTestApi
        {
            Respond = (path, body) =>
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
            },
            NextPage = path => path == Comparison + "?per_page=100&page=1"
                ? "https://api.github.com" + Comparison + "?per_page=100&page=2" : null
        };
        using GitHubTestConnection connection = api.Connect();

        if (!complete)
        {
            PullRequestAccessException error = await Assert.ThrowsAsync<PullRequestAccessException>(() =>
                connection.PullRequests.GetDetailsAsync(Origin, GitHubTestApi.Identity(), CancellationToken.None));
            Assert.Equal(PullRequestFailureKind.IncompleteDetail, error.Kind);
            return;
        }

        PullRequestEvidenceDto evidence = (await connection.PullRequests.GetDetailsAsync(Origin, GitHubTestApi.Identity(), CancellationToken.None)).Evidence;

        Assert.Equal(251, evidence.Commits.Length);
        Assert.Equal("head", evidence.Commits[^1].Id);
        Assert.Equal(2, api.Requests.Count(request => request.Path.StartsWith(Comparison, StringComparison.Ordinal)));
        Assert.DoesNotContain(api.Requests, request => request.Path.Contains("/pulls/42/commits", StringComparison.Ordinal));

        static object Commit(string sha) => new { sha, commit = new { author = new { name = "Author" }, message = "Reason" } };
    }

    /// <summary>
    /// Refuses a next link to another repository, pull request, resource, host or scheme, or one with user info
    /// or a fragment, and never requests it.
    /// </summary>
    [Theory]
    [InlineData("https://api.github.com/repositories/999/pulls/42/files?per_page=100&page=2")]
    [InlineData("https://api.github.com/repositories/123/pulls/7/files?per_page=100&page=2")]
    [InlineData("https://api.github.com/repositories/123/issues/42/comments?per_page=100&page=2")]
    [InlineData("https://other.example/repositories/123/pulls/42/files?per_page=100&page=2")]
    [InlineData("http://api.github.com/repositories/123/pulls/42/files?per_page=100&page=2")]
    [InlineData("https://user@api.github.com/repositories/123/pulls/42/files?per_page=100&page=2")]
    [InlineData("https://github.com/repositories/123/pulls/42/files?per_page=100&page=2")]
    [InlineData("https://api.github.com/repositories/123/pulls/42/files?per_page=100&page=2#fragment")]
    [InlineData("https://api.github.com/repos/other/repo/pulls/42/files?per_page=100&page=2")]
    public async Task Details_RejectsPaginationOutsideTheVerifiedRepositoryResource(string next)
    {
        using var api = new GitHubTestApi
        {
            Respond = (path, body) => GitHubTestApi.Detail(path, body),
            NextPage = path => path.Contains("/files?") ? next : null
        };
        using GitHubTestConnection connection = api.Connect();

        PullRequestAccessException error = await Assert.ThrowsAsync<PullRequestAccessException>(() =>
            connection.PullRequests.GetDetailsAsync(Origin, GitHubTestApi.Identity(), CancellationToken.None));

        Assert.Equal(PullRequestFailureKind.InvalidResponse, error.Kind);
        Assert.DoesNotContain(api.Requests, request => request.Path.StartsWith("/repositories/", StringComparison.Ordinal));
    }

    /// <summary>
    /// Still loads when repository rules are unavailable on the plan, reports that as a non-blocking policy and
    /// keeps the other requirements.
    /// </summary>
    [Fact]
    public async Task Details_LoadsWithoutPlanRestrictedRulesAndPreservesOtherRequirements()
    {
        using var api = new GitHubTestApi
        {
            Respond = (path, body) => path.Contains("/rules/branches/")
                ? new HttpResponseMessage(HttpStatusCode.Forbidden)
                {
                    Content = new StringContent(JsonSerializer.Serialize(new { message = RulesPlanMessage }))
                }
                : GitHubTestApi.Detail(path, body)
        };
        using GitHubTestConnection connection = api.Connect();

        (PullRequestSnapshotDto Observation, PullRequestEvidenceDto Evidence) result = await connection.PullRequests.GetDetailsAsync(Origin, GitHubTestApi.Identity(), CancellationToken.None);

        Assert.Equal(GitHubTestApi.Identity(), result.Observation.Identity);
        Assert.Single(result.Evidence.Commits);
        Assert.Single(result.Evidence.Changes);
        Assert.Equal("Provider description", result.Evidence.Description);
        Assert.Equal(1, result.Evidence.RequiredApprovals);
        Assert.Contains(result.Evidence.Policies, policy => policy.Name == "Repository rules"
            && policy.Status == "Unavailable on this GitHub plan" && !policy.IsBlocking);
        Assert.Contains(result.Evidence.Policies, policy => policy.Name == "missing" && policy.IsBlocking && policy.Status == "Pending");
        Assert.Contains(result.Evidence.Policies, policy => policy.Name == "Required approvals" && policy.IsBlocking && policy.Status == "Pending");
    }

    /// <summary>
    /// Fails on any other rules error with the kind of its status code and keeps the response body out of the
    /// exception.
    /// </summary>
    [Theory]
    [InlineData(HttpStatusCode.Forbidden, "{\"message\":\"Resource not accessible by personal access token\"}", PullRequestFailureKind.Permission)]
    [InlineData(HttpStatusCode.Forbidden, "{\"message\":123}", PullRequestFailureKind.Permission)]
    [InlineData(HttpStatusCode.Forbidden, "invalid JSON test-secret", PullRequestFailureKind.Permission)]
    [InlineData(HttpStatusCode.Unauthorized, "{\"message\":\"" + RulesPlanMessage + "\"}", PullRequestFailureKind.Authentication)]
    [InlineData(HttpStatusCode.NotFound, "{\"message\":\"" + RulesPlanMessage + "\"}", PullRequestFailureKind.Unavailable)]
    public async Task Details_RejectsRulesAuthorizationAndUnexpectedErrors(HttpStatusCode status, string body, PullRequestFailureKind kind)
    {
        using var api = new GitHubTestApi
        {
            Respond = (path, request) => path.Contains("/rules/branches/")
                ? new HttpResponseMessage(status) { Content = new StringContent(body) }
                : GitHubTestApi.Detail(path, request)
        };
        using GitHubTestConnection connection = api.Connect();

        PullRequestAccessException error = await Assert.ThrowsAsync<PullRequestAccessException>(() =>
            connection.PullRequests.GetDetailsAsync(Origin, GitHubTestApi.Identity(), CancellationToken.None));

        Assert.Equal(kind, error.Kind);
        Assert.DoesNotContain("test-secret", error.ToString());
    }

    /// <summary>
    /// Ignores the plan message on the rules endpoint only, and not when the rate limit is exhausted.
    /// </summary>
    [Fact]
    public async Task Details_DoesNotIgnorePlanMessageOnAnotherEndpointOrRateLimit()
    {
        using var api = new GitHubTestApi
        {
            Respond = (path, request) => path.Contains("/files?")
                ? new HttpResponseMessage(HttpStatusCode.Forbidden)
                {
                    Content = new StringContent(JsonSerializer.Serialize(new { message = RulesPlanMessage }))
                }
                : GitHubTestApi.Detail(path, request)
        };
        using GitHubTestConnection connection = api.Connect();
        IPullRequestQueryService service = connection.PullRequests;
        Assert.Equal(PullRequestFailureKind.Permission, (await Assert.ThrowsAsync<PullRequestAccessException>(() =>
            service.GetDetailsAsync(Origin, GitHubTestApi.Identity(), CancellationToken.None))).Kind);

        api.Respond = (path, request) =>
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
        Assert.Equal(PullRequestFailureKind.RateLimit, (await Assert.ThrowsAsync<PullRequestAccessException>(() =>
            service.GetDetailsAsync(Origin, GitHubTestApi.Identity(), CancellationToken.None))).Kind);
    }

    /// <summary>
    /// Fails when fewer files arrive than announced, and on GraphQL errors without leaking their text.
    /// </summary>
    [Fact]
    public async Task Details_RejectsApiTruncationAndPartialGraphQlErrors()
    {
        using var api = new GitHubTestApi { Respond = (path, body) => path.Contains("/files?") ? Array.Empty<object>() : GitHubTestApi.Detail(path, body) };
        using GitHubTestConnection connection = api.Connect();
        IPullRequestQueryService service = connection.PullRequests;
        PullRequestAccessException truncated = await Assert.ThrowsAsync<PullRequestAccessException>(() => service.GetDetailsAsync(Origin, GitHubTestApi.Identity(), CancellationToken.None));
        Assert.Contains("incomplete", truncated.Message);
        api.Respond = (path, body) => path == "/graphql" ? new { data = new { }, errors = new[] { new { message = "private token test-secret" } } } : GitHubTestApi.Detail(path, body);
        PullRequestAccessException partial = await Assert.ThrowsAsync<PullRequestAccessException>(() => service.GetDetailsAsync(Origin, GitHubTestApi.Identity(), CancellationToken.None));
        Assert.DoesNotContain("test-secret", partial.ToString());
    }

    /// <summary>
    /// Derives added, modified and removed lines from the patch only when it accounts for the announced totals.
    /// Otherwise all three stay null.
    /// </summary>
    [Theory]
    [InlineData("@@ -1,2 +1,4 @@\n-old1\n-old2\n+new1\n+new2\n+new3\n+new4", 2, 2, 0)]
    [InlineData("@@ -1,2 +1,4 @@\n-old1\n+new1", null, null, null)]
    public async Task Files_CountsReplacementsOnlyWhenPatchTotalsAreComplete(string patch, int? added, int? modified, int? removed)
    {
        using var api = new GitHubTestApi
        {
            Respond = (path, body) => path.Contains("/files?")
            ? new[] { new { filename = "file.cs", status = "modified", additions = 4, deletions = 2, patch } }
            : GitHubTestApi.Detail(path, body)
        };
        using GitHubTestConnection connection = api.Connect();
        PullRequestEvidenceDto evidence = (await connection.PullRequests.GetDetailsAsync(Origin, GitHubTestApi.Identity(), CancellationToken.None)).Evidence;
        PullRequestChangeDto change = Assert.Single(evidence.Changes);
        Assert.Equal(added, change.AddedLines);
        Assert.Equal(modified, change.ModifiedLines);
        Assert.Equal(removed, change.RemovedLines);
    }

    /// <summary>
    /// Counts a removal and an insertion as a replacement only when no unchanged line lies between them, in
    /// every hunk. The marker for a missing final newline does not split a replacement.
    /// </summary>
    [Theory]
    [InlineData("@@ -1,3 +1,3 @@\n keep\n-old\n+new\n keep\n@@ -10,1 +10,2 @@\n keep\n+added", 2, 1, 1, 1, 0)]
    [InlineData("@@ -1,1 +1,1 @@\n-old\n\\ No newline at end of file\n+new", 1, 1, 0, 1, 0)]
    [InlineData("@@ -1,3 +1,3 @@\n-old\n keep\n+new", 1, 1, 1, 0, 1)]
    public async Task Files_CountsReplacementsWithinEachRunOfChangedLines(string patch, int additions, int deletions, int added, int modified, int removed)
    {
        using var api = new GitHubTestApi
        {
            Respond = (path, body) => path.Contains("/files?", StringComparison.Ordinal)
                ? new[] { new { filename = "file.cs", status = "modified", additions, deletions, patch } }
                : GitHubTestApi.Detail(path, body)
        };
        using GitHubTestConnection connection = api.Connect();

        PullRequestEvidenceDto evidence = (await connection.PullRequests.GetDetailsAsync(Origin, GitHubTestApi.Identity(), CancellationToken.None)).Evidence;

        PullRequestChangeDto change = Assert.Single(evidence.Changes);
        Assert.Equal(added, change.AddedLines);
        Assert.Equal(modified, change.ModifiedLines);
        Assert.Equal(removed, change.RemovedLines);
    }

    /// <summary>
    /// Leaves the line counts out when a hunk header of the patch cannot be read, even when the changed lines
    /// add up to the announced totals.
    /// </summary>
    [Fact]
    public async Task Files_LeavesLineCountsOutWhenAHunkHeaderCannotBeRead()
    {
        using var api = new GitHubTestApi
        {
            Respond = (path, body) => path.Contains("/files?", StringComparison.Ordinal)
                ? new[] { new { filename = "file.cs", status = "modified", additions = 1, deletions = 0, patch = "@@ malformed @@\n+line" } }
                : GitHubTestApi.Detail(path, body)
        };
        using GitHubTestConnection connection = api.Connect();

        PullRequestEvidenceDto evidence = (await connection.PullRequests.GetDetailsAsync(Origin, GitHubTestApi.Identity(), CancellationToken.None)).Evidence;

        PullRequestChangeDto change = Assert.Single(evidence.Changes);
        Assert.Equal("Edit", change.ChangeType);
        Assert.Null(change.AddedLines);
        Assert.Null(change.ModifiedLines);
        Assert.Null(change.RemovedLines);
    }

    /// <summary>
    /// Maps each file status to its change type. A whole-file change takes its line counts from the announced
    /// totals; any other change without a patch has no line counts.
    /// </summary>
    [Theory]
    [InlineData("added", 3, 0, "Add", 3, 0, 0)]
    [InlineData("removed", 0, 2, "Delete", 0, 0, 2)]
    [InlineData("copied", 0, 0, "Copy", null, null, null)]
    [InlineData("modified", 1, 1, "Edit", null, null, null)]
    public async Task Files_MapsStatusToChangeTypeAndCountsWholeFileChanges(string status, int additions, int deletions, string changeType, int? added, int? modified, int? removed)
    {
        using var api = new GitHubTestApi
        {
            Respond = (path, body) => path.Contains("/files?", StringComparison.Ordinal)
                ? new[] { new { filename = "file.cs", status, additions, deletions } }
                : GitHubTestApi.Detail(path, body)
        };
        using GitHubTestConnection connection = api.Connect();

        PullRequestEvidenceDto evidence = (await connection.PullRequests.GetDetailsAsync(Origin, GitHubTestApi.Identity(), CancellationToken.None)).Evidence;

        PullRequestChangeDto change = Assert.Single(evidence.Changes);
        Assert.Equal(changeType, change.ChangeType);
        Assert.Equal(added, change.AddedLines);
        Assert.Equal(modified, change.ModifiedLines);
        Assert.Equal(removed, change.RemovedLines);
    }

    /// <summary>
    /// Shows the review decision as the status of the approval policy, pending while no decision exists.
    /// </summary>
    [Theory]
    [InlineData("APPROVED", "Approved")]
    [InlineData("CHANGES_REQUESTED", "Rejected")]
    [InlineData("REVIEW_REQUIRED", "Pending")]
    [InlineData(null, "Pending")]
    public async Task Details_MapsTheReviewDecisionToTheApprovalPolicy(string? decision, string expected)
    {
        using var api = new GitHubTestApi
        {
            Respond = (path, body) =>
            {
                JsonNode result = JsonSerializer.SerializeToNode(GitHubTestApi.Detail(path, body))!;
                if (path == "/graphql")
                {
                    result["data"]!["repository"]!["pullRequest"]!["reviewDecision"] = decision;
                }

                return result;
            }
        };
        using GitHubTestConnection connection = api.Connect();

        PullRequestEvidenceDto evidence = (await connection.PullRequests.GetDetailsAsync(Origin, GitHubTestApi.Identity(), CancellationToken.None)).Evidence;

        PullRequestPolicyDto approvals = Assert.Single(evidence.Policies, policy => policy.Name == "Required approvals");
        Assert.True(approvals.IsBlocking);
        Assert.Equal(expected, approvals.Status);
    }

    /// <summary>
    /// Pages review threads and checks separately. The second request skips the list that is already complete.
    /// </summary>
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task Details_PaginatesThreadsAndChecksIndependently(bool pageThreads)
    {
        using var api = new GitHubTestApi
        {
            Respond = (path, body) =>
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

            if (second)
            {
                Assert.False(variables.GetProperty(pageThreads ? "readChecks" : "readThreads").GetBoolean());
            }

            return result;
        }
        };
        using GitHubTestConnection connection = api.Connect();
        PullRequestEvidenceDto evidence = (await connection.PullRequests.GetDetailsAsync(Origin, GitHubTestApi.Identity(), CancellationToken.None)).Evidence;
        Assert.Equal(pageThreads ? 8 : 5, evidence.CommentCount);
        Assert.Equal(2, api.Requests.Count(request => request.Path == "/graphql"));
    }

    /// <summary>
    /// Keeps the review decision and the branch protection of the first page when a later page reports others.
    /// </summary>
    [Fact]
    public async Task Details_KeepsReviewDecisionAndProtectionFromTheFirstPage()
    {
        using var api = new GitHubTestApi
        {
            Respond = (path, body) =>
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
            }
        };
        using GitHubTestConnection connection = api.Connect();

        PullRequestEvidenceDto evidence = (await connection.PullRequests.GetDetailsAsync(Origin, GitHubTestApi.Identity(), CancellationToken.None)).Evidence;

        Assert.Equal("Pending", Assert.Single(evidence.Policies, policy => policy.Name == "Required approvals").Status);
        Assert.Contains(evidence.Policies, policy => policy.Name == "missing" && policy.IsBlocking && policy.Status == "Pending");
    }

    /// <summary>
    /// Fails when the head moves between reads, and when pagination cannot be completed.
    /// </summary>
    [Fact]
    public async Task Details_RejectsHeadChangesAndBrokenGraphQlCursors()
    {
        using var api = new GitHubTestApi();
        var changeHead = true;
        api.Respond = (path, body) =>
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
        using GitHubTestConnection connection = api.Connect();
        IPullRequestQueryService service = connection.PullRequests;
        Assert.Contains("changed", (await Assert.ThrowsAsync<PullRequestAccessException>(() => service.GetDetailsAsync(Origin, GitHubTestApi.Identity(), CancellationToken.None))).Message);
        changeHead = false;
        Assert.Contains("incomplete", (await Assert.ThrowsAsync<PullRequestAccessException>(() => service.GetDetailsAsync(Origin, GitHubTestApi.Identity(), CancellationToken.None))).Message);
    }

    /// <summary>
    /// Maps GitHub's merge and check states onto the merge and policy statuses the review screen shows.
    /// </summary>
    [Theory]
    [InlineData("dirty", "FAILURE", "Conflicts", "Rejected")]
    [InlineData("blocked", "PENDING", "RejectedByPolicy", "Queued")]
    [InlineData("behind", "IN_PROGRESS", "Queued", "Running")]
    [InlineData("unknown", "NEUTRAL", "NotSet", "Approved")]
    [InlineData("clean", "SKIPPED", "Succeeded", "Approved")]
    public async Task Details_MapsProviderEvaluationStatesToTheReviewScreen(string merge, string check, string expectedMerge, string expectedCheck)
    {
        using var api = new GitHubTestApi
        {
            Respond = (path, body) =>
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
        }
        };
        using GitHubTestConnection connection = api.Connect();
        PullRequestEvidenceDto evidence = (await connection.PullRequests.GetDetailsAsync(Origin, GitHubTestApi.Identity(), CancellationToken.None)).Evidence;
        Assert.Equal(expectedMerge, evidence.MergeStatus);
        Assert.Equal(expectedCheck, Assert.Single(evidence.Policies, policy => policy.Name == "build").Status);
    }

    /// <summary>
    /// Reports zero counts, no required approvals and no policies for a pull request without comments,
    /// protection or checks.
    /// </summary>
    [Fact]
    public async Task Details_PreservesZeroCommentsAndAbsentProtectionAndChecks()
    {
        using var api = new GitHubTestApi
        {
            Respond = (path, body) =>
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
        }
        };
        using GitHubTestConnection connection = api.Connect();
        PullRequestEvidenceDto evidence = (await connection.PullRequests.GetDetailsAsync(Origin, GitHubTestApi.Identity(), CancellationToken.None)).Evidence;
        Assert.Equal(0, evidence.CommentCount);
        Assert.Equal(0, evidence.ActiveThreads);
        Assert.Equal(0, evidence.ResolvedThreads);
        Assert.Null(evidence.RequiredApprovals);
        Assert.Empty(evidence.Policies);
    }

    /// <summary>
    /// Reports required conversation resolution as a blocking policy, from branch protection or from rules,
    /// pending until the inline thread is resolved.
    /// </summary>
    [Theory]
    [InlineData(false, false)]
    [InlineData(false, true)]
    [InlineData(true, false)]
    [InlineData(true, true)]
    public async Task Details_RespectsRequiredInlineResolutionWithoutBlockingOnGeneralDiscussion(bool fromRules, bool resolved)
    {
        using var api = new GitHubTestApi
        {
            Respond = (path, body) =>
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
        }
        };
        using GitHubTestConnection connection = api.Connect();
        PullRequestEvidenceDto evidence = (await connection.PullRequests.GetDetailsAsync(Origin, GitHubTestApi.Identity(), CancellationToken.None)).Evidence;
        PullRequestPolicyDto policy = Assert.Single(evidence.Policies, policy => policy.Name == "Required conversation resolution");
        Assert.True(policy.IsBlocking);
        Assert.Equal(resolved ? "Approved" : "Pending", policy.Status);
        Assert.Equal(resolved ? 0 : 1, evidence.ActiveThreads);
    }

    /// <summary>
    /// Keeps a required check pending when the passing check of that name was reported by another app.
    /// </summary>
    [Theory]
    [InlineData(99, true)]
    [InlineData(15, false)]
    public async Task Details_MatchesARequiredCheckToTheAppThatMustReportIt(long reportingApp, bool satisfied)
    {
        using var api = new GitHubTestApi
        {
            Respond = (path, body) =>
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
            }
        };
        using GitHubTestConnection connection = api.Connect();

        PullRequestEvidenceDto evidence = (await connection.PullRequests.GetDetailsAsync(Origin, GitHubTestApi.Identity(), CancellationToken.None)).Evidence;

        Assert.Contains(evidence.Policies, policy => policy.Name == "build" && policy.Status == "Approved" && policy.IsBlocking);
        Assert.Equal(!satisfied, evidence.Policies.Any(policy => policy.Name == "build" && policy.Status == "Pending" && policy.IsBlocking));
    }

    /// <summary>
    /// Keeps a required check pending when only an optional check of the same name passed.
    /// </summary>
    [Fact]
    public async Task Details_DoesNotTreatAnAdvisoryNamesakeAsAPassedRequiredCheck()
    {
        using var api = new GitHubTestApi
        {
            Respond = (path, body) =>
        {
            JsonNode result = JsonSerializer.SerializeToNode(GitHubTestApi.Detail(path, body))!;
            if (path == "/graphql")
            {
                result["data"]!["repository"]!["pullRequest"]!["commits"]!["nodes"]![0]!["commit"]!["statusCheckRollup"]!["contexts"]!["nodes"]![0]!["isRequired"] = false;
            }

            return result;
        }
        };
        using GitHubTestConnection connection = api.Connect();
        PullRequestEvidenceDto evidence = (await connection.PullRequests.GetDetailsAsync(Origin, GitHubTestApi.Identity(), CancellationToken.None)).Evidence;
        Assert.Contains(evidence.Policies, policy => policy.Name == "build" && policy.Status == "Approved" && !policy.IsBlocking);
        Assert.Contains(evidence.Policies, policy => policy.Name == "build" && policy.Status == "Pending" && policy.IsBlocking);
    }

    /// <summary>
    /// Fails after a single request on 401, 403, 404, 429 and 301, with the response body kept out of the
    /// exception.
    /// </summary>
    [Theory]
    [InlineData(HttpStatusCode.Unauthorized)]
    [InlineData(HttpStatusCode.Forbidden)]
    [InlineData(HttpStatusCode.NotFound)]
    [InlineData(HttpStatusCode.TooManyRequests)]
    [InlineData(HttpStatusCode.MovedPermanently)]
    public async Task Access_SanitizesProviderErrorsAndDoesNotFollowRedirects(HttpStatusCode status)
    {
        using var api = new GitHubTestApi { Status = status, Respond = (_, _) => new { message = "private test-secret" } };
        using GitHubTestConnection connection = api.Connect();
        PullRequestAccessException error = await Assert.ThrowsAsync<PullRequestAccessException>(() => connection.PullRequests.ListActiveAsync(Origin, CancellationToken.None));
        Assert.DoesNotContain("test-secret", error.ToString());
        Assert.Single(api.Requests);
    }

    /// <summary>
    /// Treats a response that arrives from another URI as a host misconfiguration, not as a provider failure.
    /// </summary>
    [Fact]
    public async Task ListActiveAsync_TransportFollowedRedirect_ThrowsInvalidOperationException()
    {
        using var api = new GitHubTestApi
        {
            SendResponse = _ => Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK)
            {
                RequestMessage = new HttpRequestMessage(HttpMethod.Get, "https://other.example/repos/team/repo/pulls"),
                Content = new StringContent("[]")
            })
        };
        using GitHubTestConnection connection = api.Connect();

        await Assert.ThrowsAsync<InvalidOperationException>(() =>
            connection.PullRequests.ListActiveAsync(Origin, CancellationToken.None));
    }

    /// <summary>
    /// Fails without a token before any request, with the instruction the host supplied, and honors
    /// cancellation before and during a request.
    /// </summary>
    [Fact]
    public async Task Access_RejectsMissingTokenAndPreservesCancellationBeforeAndDuringRequests()
    {
        using var api = new GitHubTestApi();
        using GitHubTestConnection connection = api.Connect(() => null);
        IPullRequestQueryService service = connection.PullRequests;
        PullRequestAccessException missing = await Assert.ThrowsAsync<PullRequestAccessException>(() => service.ListActiveAsync(Origin, CancellationToken.None));
        Assert.Equal(PullRequestFailureKind.MissingCredentials, missing.Kind);
        Assert.Equal(GitHubTestApi.MissingTokenMessage, missing.Message);
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => service.ListActiveAsync(Origin, new CancellationToken(true)));
        Assert.Empty(api.Requests);
        using var pending = new GitHubTestApi { SendResponse = async signal => { await Task.Delay(Timeout.InfiniteTimeSpan, signal); return new(); } };
        using GitHubTestConnection connected = pending.Connect();
        using var cancellation = new CancellationTokenSource();
        Task<IReadOnlyList<PullRequestPreviewDto>> request = connected.PullRequests.ListActiveAsync(Origin, cancellation.Token);
        cancellation.Cancel();
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => request);
        Assert.True(pending.Signal.IsCancellationRequested);
    }

    /// <summary>
    /// Keeps exception and body text out of the failure for a network error, a timeout and malformed JSON.
    /// </summary>
    [Theory]
    [InlineData("network")]
    [InlineData("timeout")]
    [InlineData("json")]
    public async Task Access_SanitizesNetworkTimeoutAndMalformedJsonFailures(string failure)
    {
        using var api = new GitHubTestApi
        {
            SendResponse = _ => failure switch
        {
            "network" => throw new HttpRequestException("private test-secret"),
            "timeout" => throw new OperationCanceledException("private test-secret"),
            _ => Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK) { Content = new StringContent("invalid JSON test-secret") })
        }
        };
        using GitHubTestConnection connection = api.Connect();
        PullRequestAccessException error = await Assert.ThrowsAsync<PullRequestAccessException>(() => connection.PullRequests.ListActiveAsync(Origin, CancellationToken.None));
        Assert.DoesNotContain("test-secret", error.ToString());
    }

    /// <summary>
    /// Refuses a token with a line break or a non-ASCII character as a credentials problem, before any request
    /// and without repeating the token.
    /// </summary>
    [Theory]
    [InlineData("test-secret\n")]
    [InlineData("test-secret\r\n")]
    [InlineData("test-sécret")]
    public async Task Access_RejectsATokenThatCannotBeSentBeforeAnyRequest(string token)
    {
        using var api = new GitHubTestApi();
        using GitHubTestConnection connection = api.Connect(() => token);

        PullRequestAccessException error = await Assert.ThrowsAsync<PullRequestAccessException>(() =>
            connection.PullRequests.ListActiveAsync(Origin, CancellationToken.None));

        Assert.Equal(PullRequestFailureKind.MissingCredentials, error.Kind);
        Assert.DoesNotContain(token.Trim(), error.ToString(), StringComparison.Ordinal);
        Assert.Empty(api.Requests);
    }

    /// <summary>
    /// Gives up with an unavailable failure when the response body stops arriving, after the client's timeout
    /// and without a caller cancellation.
    /// </summary>
    [Fact]
    public async Task Access_FailsAsUnavailableWhenTheResponseBodyStalls()
    {
        using var api = new GitHubTestApi
        {
            Respond = (_, _) => new HttpResponseMessage(HttpStatusCode.OK)
            {
                Content = new ScriptedContent(_ => Task.FromResult<Stream>(new StalledStream()))
            }
        };
        using GitHubTestConnection connection = api.Connect();
        connection.Http.Timeout = TimeSpan.FromMilliseconds(250);

        PullRequestAccessException error = await Assert.ThrowsAsync<PullRequestAccessException>(() =>
            connection.PullRequests
                .ListActiveAsync(Origin, CancellationToken.None).WaitAsync(TimeSpan.FromSeconds(10)));

        Assert.Equal(PullRequestFailureKind.Unavailable, error.Kind);
        Assert.Single(api.Requests);
    }

    /// <summary>
    /// Releases a failed response even when its error body cannot be read.
    /// </summary>
    [Fact]
    public async Task Access_DisposesAFailedResponseWhoseBodyCannotBeRead()
    {
        using var body = new ScriptedContent(_ => throw new OperationCanceledException("Body read aborted."));
        using var api = new GitHubTestApi
        {
            Respond = (path, request) => path.Contains("/rules/branches/", StringComparison.Ordinal)
                ? new HttpResponseMessage(HttpStatusCode.Forbidden) { Content = body }
                : GitHubTestApi.Detail(path, request)
        };
        using GitHubTestConnection connection = api.Connect();

        PullRequestAccessException error = await Assert.ThrowsAsync<PullRequestAccessException>(() =>
            connection.PullRequests.GetDetailsAsync(Origin, GitHubTestApi.Identity(), CancellationToken.None));

        Assert.Equal(PullRequestFailureKind.Unavailable, error.Kind);
        Assert.True(body.Disposed);
    }

    /// <summary>
    /// Repeats a read once after a gateway fault or a lost connection and then returns its result.
    /// </summary>
    [Theory]
    [InlineData(HttpStatusCode.BadGateway)]
    [InlineData(HttpStatusCode.ServiceUnavailable)]
    [InlineData(HttpStatusCode.GatewayTimeout)]
    [InlineData(null)]
    public async Task Access_RepeatsAReadAfterATransientFailure(HttpStatusCode? fault)
    {
        var attempts = 0;
        using var api = new GitHubTestApi();
        api.Respond = (_, _) =>
        {
            if (Interlocked.Increment(ref attempts) > 1)
            {
                return Array.Empty<object>();
            }

            return fault is { } status ? new HttpResponseMessage(status) : throw new HttpRequestException("Connection lost.");
        };
        using GitHubTestConnection connection = api.Connect();

        IReadOnlyList<PullRequestPreviewDto> pulls = await connection.PullRequests.ListActiveAsync(Origin, CancellationToken.None);

        Assert.Empty(pulls);
        Assert.Equal(2, api.Requests.Count);
    }

    /// <summary>
    /// Stops after two repeats of a read that keeps failing, and does not wait out a long <c>Retry-After</c>.
    /// </summary>
    [Theory]
    [InlineData(null, 3)]
    [InlineData("120", 1)]
    public async Task Access_StopsRepeatingAReadThatKeepsFailing(string? retryAfter, int requests)
    {
        using var api = new GitHubTestApi
        {
            Respond = (_, _) =>
            {
                var response = new HttpResponseMessage(HttpStatusCode.ServiceUnavailable);
                if (retryAfter is not null)
                {
                    response.Headers.TryAddWithoutValidation("Retry-After", retryAfter);
                }

                return response;
            }
        };
        using GitHubTestConnection connection = api.Connect();

        PullRequestAccessException error = await Assert.ThrowsAsync<PullRequestAccessException>(() =>
            connection.PullRequests.ListActiveAsync(Origin, CancellationToken.None));

        Assert.Equal(PullRequestFailureKind.Unavailable, error.Kind);
        Assert.Equal(requests, api.Requests.Count);
    }

    /// <summary>
    /// Tells how long to wait when GitHub rate limits a request, from <c>Retry-After</c> or from the reset time,
    /// and does not repeat the request.
    /// </summary>
    [Theory]
    [InlineData(HttpStatusCode.TooManyRequests, true, "30 seconds")]
    [InlineData(HttpStatusCode.Forbidden, false, "60 minutes")]
    public async Task Access_ReportsHowLongToWaitWhenRateLimited(HttpStatusCode status, bool retryAfter, string expected)
    {
        using var api = new GitHubTestApi
        {
            Respond = (_, _) =>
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
            }
        };
        using GitHubTestConnection connection = api.Connect();

        PullRequestAccessException error = await Assert.ThrowsAsync<PullRequestAccessException>(() =>
            connection.PullRequests.ListActiveAsync(Origin, CancellationToken.None));

        Assert.Equal(PullRequestFailureKind.RateLimit, error.Kind);
        Assert.Contains(expected, error.Message, StringComparison.Ordinal);
        Assert.Single(api.Requests);
    }
}

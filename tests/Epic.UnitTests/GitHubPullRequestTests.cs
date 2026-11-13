using System.Net;
using System.Text.Json;
using System.Text.Json.Nodes;
using Epic.Connectors.GitHub;
using Epic.Connectors.GitHub.PullRequests;
using Epic.Reviews.Contracts.PullRequests;
using Xunit;

namespace Epic.UnitTests;

[Trait("Requirement", "github-pull-requests")]
public sealed class GitHubPullRequestTests
{
    private const string Origin = "https://github.com/team/repo.git";
    private const string RulesPlanMessage = "Upgrade to GitHub Pro or make this repository public to enable this feature.";

    [Theory]
    [InlineData("https://github.com/Team/repo.git")]
    [InlineData("https://user@github.com/Team/repo/")]
    [InlineData("git@github.com:Team/repo.git")]
    [InlineData("ssh://git@github.com/Team/repo.git")]
    [InlineData("ssh://git@github.com:22/Team/repo")]
    public void Origin_AcceptsCloneForms(string origin)
    {
        Assert.Equal(new("Team", "repo"), GitHubRepositoryAddress.Parse(origin));
    }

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
        using var connection = api.Connect(() => throw new InvalidOperationException("Credentials must remain unread."));
        var service = new GitHubPullRequestQueryService(connection);
        Assert.Null(GitHubRepositoryAddress.Parse(origin));
        await Assert.ThrowsAsync<PullRequestAccessException>(() => service.ListActiveAsync(origin, CancellationToken.None));
        Assert.Empty(api.Requests);
    }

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
        using var connection = api.Connect();
        var pulls = await new GitHubPullRequestQueryService(connection).ListActiveAsync(Origin, CancellationToken.None);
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

    [Theory]
    [InlineData("open", null, "Active")]
    [InlineData("closed", null, "Abandoned")]
    [InlineData("closed", "2026-11-02T12:00:00Z", "Completed")]
    public async Task Metadata_ReadsOnlyTheSelectedPullIncludingDeletedForks(string state, string? merged, string expected)
    {
        using var api = new GitHubTestApi { Respond = (path, _) => path.Contains("/reviews?") ? Array.Empty<object>() : GitHubTestApi.Pull(state: state, merged: merged, deletedFork: true) };
        using var connection = api.Connect();
        var preview = await new GitHubPullRequestQueryService(connection).GetAsync(Origin, GitHubTestApi.Identity(), CancellationToken.None);
        Assert.Equal(expected, preview.Observation.Status);
        Assert.Null(preview.Observation.SourceRepository);
        Assert.Equal(state == "closed", preview.Observation.ClosedAtUtc is not null);
        Assert.Equal("/repos/team/repo/pulls/42", api.Requests.First().Path);
        Assert.Equal(2, api.Requests.Count);
    }

    [Theory]
    [InlineData("number:0")]
    [InlineData("number:-1")]
    [InlineData("number:2147483648")]
    [InlineData("external:42")]
    public async Task Metadata_RejectsInvalidLocatorsBeforeCredentials(string reference)
    {
        using var api = new GitHubTestApi();
        using var connection = api.Connect(() => throw new InvalidOperationException("No credentials expected."));
        var service = new GitHubPullRequestQueryService(connection);
        var identity = GitHubTestApi.Identity() with { Reference = reference };
        await Assert.ThrowsAsync<PullRequestAccessException>(() => service.GetAsync(Origin, identity, CancellationToken.None));
        await Assert.ThrowsAsync<PullRequestAccessException>(() => service.GetDetailsAsync(Origin, identity, CancellationToken.None));
        Assert.Empty(api.Requests);
    }

    [Fact]
    public async Task Metadata_RejectsAnotherProviderBeforeCredentialsAndAnotherRepositoryBeforeDetails()
    {
        using var api = new GitHubTestApi { Respond = (_, _) => GitHubTestApi.Pull() };
        using var connection = api.Connect();
        var service = new GitHubPullRequestQueryService(connection);
        await Assert.ThrowsAsync<PullRequestAccessException>(() => service.GetAsync(Origin,
            GitHubTestApi.Identity() with { Repository = new("ado", "team", "123") }, CancellationToken.None));
        Assert.Empty(api.Requests);
        await Assert.ThrowsAsync<PullRequestAccessException>(() => service.GetDetailsAsync(Origin, GitHubTestApi.Identity(repository: 999), CancellationToken.None));
        Assert.Single(api.Requests);
    }

    [Theory]
    [InlineData(false, 1, 0, 5)]
    [InlineData(true, 1, 1, 8)]
    public async Task Details_CombinesCommitsFilesVotesPoliciesAndPagedConversations(bool paginate, int active, int resolved, int comments)
    {
        using var api = new GitHubTestApi { Respond = (path, body) => GitHubTestApi.Detail(path, body, paginate) };
        using var connection = api.Connect();
        var result = await new GitHubPullRequestQueryService(connection).GetDetailsAsync(Origin, GitHubTestApi.Identity(), CancellationToken.None);
        Assert.Equal(GitHubTestApi.Identity(), result.Observation.Identity);
        var evidence = result.Evidence;
        Assert.Equal("commit", Assert.Single(evidence.Commits).Id);
        var change = Assert.Single(evidence.Changes);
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
        if (paginate) Assert.Contains(evidence.Policies, policy => policy.Name == "advisory" && !policy.IsBlocking);
        Assert.Equal(active, evidence.ActiveThreads);
        Assert.Equal(resolved, evidence.ResolvedThreads);
        Assert.Equal(comments, evidence.CommentCount);
        Assert.Equal("Succeeded", evidence.MergeStatus);
        Assert.Equal(paginate ? 2 : 1, api.Requests.Count(request => request.Path == "/graphql"));
    }

    [Fact]
    public async Task Details_FollowsCanonicalRepositoryIdPaginationForTheSelectedFiles()
    {
        using var api = new GitHubTestApi
        {
            Respond = (path, body) =>
            {
                JsonNode result = JsonSerializer.SerializeToNode(GitHubTestApi.Detail(path, body))!;
                if (path == "/repos/team/repo/pulls/42") result["changed_files"] = 2;
                if (path.StartsWith("/repositories/123/", StringComparison.Ordinal)) result[0]!["filename"] = "second.cs";
                return result;
            },
            NextPage = path => path.StartsWith("/repos/team/repo/pulls/42/files?", StringComparison.Ordinal)
                ? "https://api.github.com/repositories/123/pulls/42/files?per_page=100&page=2" : null
        };
        using var connection = api.Connect();

        var result = await new GitHubPullRequestQueryService(connection).GetDetailsAsync(Origin, GitHubTestApi.Identity(), CancellationToken.None);

        Assert.Equal(new[] { "new.cs", "second.cs" }, result.Evidence.Changes.Select(change => change.Path));
        Assert.Contains(api.Requests, request => request.Path == "/repositories/123/pulls/42/files?per_page=100&page=2");
    }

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
        using var connection = api.Connect();

        var error = await Assert.ThrowsAsync<PullRequestAccessException>(() =>
            new GitHubPullRequestQueryService(connection).GetDetailsAsync(Origin, GitHubTestApi.Identity(), CancellationToken.None));

        Assert.Equal(PullRequestFailureKind.InvalidResponse, error.Kind);
        Assert.DoesNotContain(api.Requests, request => request.Path.StartsWith("/repositories/", StringComparison.Ordinal));
    }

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
        using var connection = api.Connect();

        var result = await new GitHubPullRequestQueryService(connection).GetDetailsAsync(Origin, GitHubTestApi.Identity(), CancellationToken.None);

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
        using var connection = api.Connect();

        var error = await Assert.ThrowsAsync<PullRequestAccessException>(() =>
            new GitHubPullRequestQueryService(connection).GetDetailsAsync(Origin, GitHubTestApi.Identity(), CancellationToken.None));

        Assert.Equal(kind, error.Kind);
        Assert.DoesNotContain("test-secret", error.ToString());
    }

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
        using var connection = api.Connect();
        var service = new GitHubPullRequestQueryService(connection);
        Assert.Equal(PullRequestFailureKind.Permission, (await Assert.ThrowsAsync<PullRequestAccessException>(() =>
            service.GetDetailsAsync(Origin, GitHubTestApi.Identity(), CancellationToken.None))).Kind);

        api.Respond = (path, request) =>
        {
            if (!path.Contains("/rules/branches/")) return GitHubTestApi.Detail(path, request);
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

    [Fact]
    public async Task Details_RejectsApiTruncationAndPartialGraphQlErrors()
    {
        using var api = new GitHubTestApi { Respond = (path, body) => path.Contains("/files?") ? Array.Empty<object>() : GitHubTestApi.Detail(path, body) };
        using var connection = api.Connect();
        var service = new GitHubPullRequestQueryService(connection);
        var truncated = await Assert.ThrowsAsync<PullRequestAccessException>(() => service.GetDetailsAsync(Origin, GitHubTestApi.Identity(), CancellationToken.None));
        Assert.Contains("incomplete", truncated.Message);
        api.Respond = (path, body) => path == "/graphql" ? new { data = new { }, errors = new[] { new { message = "private token test-secret" } } } : GitHubTestApi.Detail(path, body);
        var partial = await Assert.ThrowsAsync<PullRequestAccessException>(() => service.GetDetailsAsync(Origin, GitHubTestApi.Identity(), CancellationToken.None));
        Assert.DoesNotContain("test-secret", partial.ToString());
    }

    [Theory]
    [InlineData("@@ -1,2 +1,4 @@\n-old1\n-old2\n+new1\n+new2\n+new3\n+new4", 2, 2, 0)]
    [InlineData("@@ -1,2 +1,4 @@\n-old1\n+new1", null, null, null)]
    public async Task Files_CountsReplacementsOnlyWhenPatchTotalsAreComplete(string patch, int? added, int? modified, int? removed)
    {
        using var api = new GitHubTestApi { Respond = (path, body) => path.Contains("/files?")
            ? new[] { new { filename = "file.cs", status = "modified", additions = 4, deletions = 2, patch } }
            : GitHubTestApi.Detail(path, body) };
        using var connection = api.Connect();
        var evidence = (await new GitHubPullRequestQueryService(connection).GetDetailsAsync(Origin, GitHubTestApi.Identity(), CancellationToken.None)).Evidence;
        var change = Assert.Single(evidence.Changes);
        Assert.Equal(added, change.AddedLines);
        Assert.Equal(modified, change.ModifiedLines);
        Assert.Equal(removed, change.RemovedLines);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task Details_PaginatesThreadsAndChecksIndependently(bool pageThreads)
    {
        using var api = new GitHubTestApi { Respond = (path, body) =>
        {
            if (path != "/graphql") return GitHubTestApi.Detail(path, body);
            var variables = body.GetProperty("variables");
            var second = variables.GetProperty(pageThreads ? "threads" : "checks").ValueKind == JsonValueKind.String;
            var result = JsonSerializer.SerializeToNode(GitHubTestApi.ReviewPage(second, paginate: true))!;
            var pull = result["data"]!["repository"]!["pullRequest"]!;
            if (pageThreads)
                pull["commits"]!["nodes"]![0]!["commit"]!["statusCheckRollup"]!["contexts"]!["pageInfo"]!["hasNextPage"] = false;
            else
                pull["reviewThreads"]!["pageInfo"]!["hasNextPage"] = false;
            if (second) Assert.False(variables.GetProperty(pageThreads ? "readChecks" : "readThreads").GetBoolean());
            return result;
        } };
        using var connection = api.Connect();
        var evidence = (await new GitHubPullRequestQueryService(connection).GetDetailsAsync(Origin, GitHubTestApi.Identity(), CancellationToken.None)).Evidence;
        Assert.Equal(pageThreads ? 8 : 5, evidence.CommentCount);
        Assert.Equal(2, api.Requests.Count(request => request.Path == "/graphql"));
    }

    [Fact]
    public async Task Details_RejectsHeadChangesAndBrokenGraphQlCursors()
    {
        using var api = new GitHubTestApi();
        var changeHead = true;
        api.Respond = (path, body) =>
        {
            if (path != "/graphql") return GitHubTestApi.Detail(path, body);
            var result = JsonSerializer.SerializeToNode(GitHubTestApi.ReviewPage(paginate: true))!;
            if (changeHead) result["data"]!["repository"]!["pullRequest"]!["headRefOid"] = "changed";
            return result;
        };
        using var connection = api.Connect();
        var service = new GitHubPullRequestQueryService(connection);
        Assert.Contains("changed", (await Assert.ThrowsAsync<PullRequestAccessException>(() => service.GetDetailsAsync(Origin, GitHubTestApi.Identity(), CancellationToken.None))).Message);
        changeHead = false;
        Assert.Contains("incomplete", (await Assert.ThrowsAsync<PullRequestAccessException>(() => service.GetDetailsAsync(Origin, GitHubTestApi.Identity(), CancellationToken.None))).Message);
    }

    [Theory]
    [InlineData("dirty", "FAILURE", "Conflicts", "Rejected")]
    [InlineData("blocked", "PENDING", "RejectedByPolicy", "Queued")]
    [InlineData("behind", "IN_PROGRESS", "Queued", "Running")]
    [InlineData("unknown", "NEUTRAL", "NotSet", "Approved")]
    [InlineData("clean", "SKIPPED", "Succeeded", "Approved")]
    public async Task Details_MapsProviderEvaluationStatesToTheReviewScreen(string merge, string check, string expectedMerge, string expectedCheck)
    {
        using var api = new GitHubTestApi { Respond = (path, body) =>
        {
            var result = JsonSerializer.SerializeToNode(GitHubTestApi.Detail(path, body))!;
            if (path == "/repos/team/repo/pulls/42") result["mergeable_state"] = merge;
            if (path == "/graphql")
            {
                var context = result["data"]!["repository"]!["pullRequest"]!["commits"]!["nodes"]![0]!["commit"]!["statusCheckRollup"]!["contexts"]!["nodes"]![0]!;
                context["conclusion"] = null;
                context["state"] = check;
            }
            return result;
        } };
        using var connection = api.Connect();
        var evidence = (await new GitHubPullRequestQueryService(connection).GetDetailsAsync(Origin, GitHubTestApi.Identity(), CancellationToken.None)).Evidence;
        Assert.Equal(expectedMerge, evidence.MergeStatus);
        Assert.Equal(expectedCheck, Assert.Single(evidence.Policies, policy => policy.Name == "build").Status);
    }

    [Fact]
    public async Task Details_PreservesZeroCommentsAndAbsentProtectionAndChecks()
    {
        using var api = new GitHubTestApi { Respond = (path, body) =>
        {
            if (path.Contains("/reviews?") || path.Contains("/rules/")) return Array.Empty<object>();
            var result = JsonSerializer.SerializeToNode(GitHubTestApi.Detail(path, body))!;
            if (path == "/graphql")
            {
                var pull = result["data"]!["repository"]!["pullRequest"]!;
                pull["comments"]!["totalCount"] = 0;
                pull["reviewDecision"] = null;
                pull["reviewThreads"]!["nodes"] = new JsonArray();
                pull["baseRef"] = null;
                pull["commits"]!["nodes"]![0]!["commit"]!["statusCheckRollup"] = null;
            }
            return result;
        } };
        using var connection = api.Connect();
        var evidence = (await new GitHubPullRequestQueryService(connection).GetDetailsAsync(Origin, GitHubTestApi.Identity(), CancellationToken.None)).Evidence;
        Assert.Equal(0, evidence.CommentCount);
        Assert.Equal(0, evidence.ActiveThreads);
        Assert.Equal(0, evidence.ResolvedThreads);
        Assert.Null(evidence.RequiredApprovals);
        Assert.Empty(evidence.Policies);
    }

    [Theory]
    [InlineData(false, false)]
    [InlineData(false, true)]
    [InlineData(true, false)]
    [InlineData(true, true)]
    public async Task Details_RespectsRequiredInlineResolutionWithoutBlockingOnGeneralDiscussion(bool fromRules, bool resolved)
    {
        using var api = new GitHubTestApi { Respond = (path, body) =>
        {
            var result = JsonSerializer.SerializeToNode(GitHubTestApi.Detail(path, body))!;
            if (path.Contains("/rules/")) result[0]!["parameters"]!["required_review_thread_resolution"] = fromRules;
            if (path == "/graphql")
            {
                var pull = result["data"]!["repository"]!["pullRequest"]!;
                pull["baseRef"]!["branchProtectionRule"]!["requiresConversationResolution"] = !fromRules;
                pull["reviewThreads"]!["nodes"]![0]!["isResolved"] = resolved;
            }
            return result;
        } };
        using var connection = api.Connect();
        var evidence = (await new GitHubPullRequestQueryService(connection).GetDetailsAsync(Origin, GitHubTestApi.Identity(), CancellationToken.None)).Evidence;
        var policy = Assert.Single(evidence.Policies, policy => policy.Name == "Required conversation resolution");
        Assert.True(policy.IsBlocking);
        Assert.Equal(resolved ? "Approved" : "Pending", policy.Status);
        Assert.Equal(resolved ? 0 : 1, evidence.ActiveThreads);
    }

    [Fact]
    public async Task Details_DoesNotTreatAnAdvisoryNamesakeAsAPassedRequiredCheck()
    {
        using var api = new GitHubTestApi { Respond = (path, body) =>
        {
            var result = JsonSerializer.SerializeToNode(GitHubTestApi.Detail(path, body))!;
            if (path == "/graphql")
                result["data"]!["repository"]!["pullRequest"]!["commits"]!["nodes"]![0]!["commit"]!["statusCheckRollup"]!["contexts"]!["nodes"]![0]!["isRequired"] = false;
            return result;
        } };
        using var connection = api.Connect();
        var evidence = (await new GitHubPullRequestQueryService(connection).GetDetailsAsync(Origin, GitHubTestApi.Identity(), CancellationToken.None)).Evidence;
        Assert.Contains(evidence.Policies, policy => policy.Name == "build" && policy.Status == "Approved" && !policy.IsBlocking);
        Assert.Contains(evidence.Policies, policy => policy.Name == "build" && policy.Status == "Pending" && policy.IsBlocking);
    }

    [Theory]
    [InlineData(HttpStatusCode.Unauthorized)]
    [InlineData(HttpStatusCode.Forbidden)]
    [InlineData(HttpStatusCode.NotFound)]
    [InlineData(HttpStatusCode.TooManyRequests)]
    [InlineData(HttpStatusCode.MovedPermanently)]
    public async Task Access_SanitizesProviderErrorsAndDoesNotFollowRedirects(HttpStatusCode status)
    {
        using var api = new GitHubTestApi { Status = status, Respond = (_, _) => new { message = "private test-secret" } };
        using var connection = api.Connect();
        var error = await Assert.ThrowsAsync<PullRequestAccessException>(() => new GitHubPullRequestQueryService(connection).ListActiveAsync(Origin, CancellationToken.None));
        Assert.DoesNotContain("test-secret", error.ToString());
        Assert.Single(api.Requests);
    }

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
        using var connection = api.Connect();

        await Assert.ThrowsAsync<InvalidOperationException>(() =>
            new GitHubPullRequestQueryService(connection).ListActiveAsync(Origin, CancellationToken.None));
    }

    [Fact]
    public async Task Access_RejectsMissingTokenAndPreservesCancellationBeforeAndDuringRequests()
    {
        using var api = new GitHubTestApi();
        using var connection = api.Connect(() => null);
        var service = new GitHubPullRequestQueryService(connection);
        Assert.Contains("EPIC_GITHUB_TOKEN", (await Assert.ThrowsAsync<PullRequestAccessException>(() => service.ListActiveAsync(Origin, CancellationToken.None))).Message);
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => service.ListActiveAsync(Origin, new CancellationToken(true)));
        Assert.Empty(api.Requests);
        using var pending = new GitHubTestApi { SendResponse = async signal => { await Task.Delay(Timeout.InfiniteTimeSpan, signal); return new(); } };
        using var connected = pending.Connect();
        using var cancellation = new CancellationTokenSource();
        var request = new GitHubPullRequestQueryService(connected).ListActiveAsync(Origin, cancellation.Token);
        cancellation.Cancel();
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => request);
        Assert.True(pending.Signal.IsCancellationRequested);
    }

    [Theory]
    [InlineData("network")]
    [InlineData("timeout")]
    [InlineData("json")]
    public async Task Access_SanitizesNetworkTimeoutAndMalformedJsonFailures(string failure)
    {
        using var api = new GitHubTestApi { SendResponse = _ => failure switch
        {
            "network" => throw new HttpRequestException("private test-secret"),
            "timeout" => throw new OperationCanceledException("private test-secret"),
            _ => Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK) { Content = new StringContent("invalid JSON test-secret") })
        } };
        using var connection = api.Connect();
        var error = await Assert.ThrowsAsync<PullRequestAccessException>(() => new GitHubPullRequestQueryService(connection).ListActiveAsync(Origin, CancellationToken.None));
        Assert.DoesNotContain("test-secret", error.ToString());
    }
}

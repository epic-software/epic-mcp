using System.Net;
using System.Text.Json;
using Epic.Connectors.GitHub.Comments;
using Epic.Reviews.Contracts.Comments;
using Epic.Reviews.Contracts.PullRequests;
using Xunit;

namespace Epic.UnitTests;

[Trait("Requirement", "github-comments")]
public sealed class GitHubCommentTests
{
    private const string Origin = "https://github.com/team/repo";

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task Comments_PostsEditsAndDeletesBothKindsWithinTheSelectedPullRequest(bool inline)
    {
        using var api = new GitHubTestApi { Respond = Response };
        using var connection = api.Connect();
        var service = new GitHubPullRequestCommentService(connection);
        var identity = GitHubTestApi.Identity();
        var comment = await service.PostAsync(Origin, identity, "Body",
            inline ? new("/src/file.cs", 3, 5, "head") : null, CancellationToken.None);
        Assert.Equal(new(identity, inline ? CommentKind.File : CommentKind.General, "10", inline ? "10" : null), comment);
        var post = api.Requests.Last();
        Assert.Equal(HttpMethod.Post, post.Method);
        Assert.Equal(inline ? "/repos/team/repo/pulls/42/comments" : "/repos/team/repo/issues/42/comments", post.Path);
        Assert.Equal("Body", post.Body.GetProperty("body").GetString());
        if (inline)
        {
            Assert.Equal("head", post.Body.GetProperty("commit_id").GetString());
            Assert.Equal("src/file.cs", post.Body.GetProperty("path").GetString());
            Assert.Equal("RIGHT", post.Body.GetProperty("side").GetString());
            Assert.Equal(3, post.Body.GetProperty("start_line").GetInt32());
            Assert.Equal(5, post.Body.GetProperty("line").GetInt32());
        }
        await service.EditAsync(Origin, comment, "Changed", CancellationToken.None);
        Assert.Equal(HttpMethod.Patch, api.Requests.Last().Method);
        Assert.Equal("Changed", api.Requests.Last().Body.GetProperty("body").GetString());
        await service.DeleteAsync(Origin, comment, CancellationToken.None);
        Assert.Equal(HttpMethod.Delete, api.Requests.Last().Method);
        Assert.Equal("/repos/team/repo/" + (inline ? "pulls" : "issues") + "/comments/10", api.Requests.Last().Path);
    }

    [Fact]
    public async Task Comments_SingleLineAnchorsOmitRangeFields()
    {
        using var api = new GitHubTestApi { Respond = Response };
        using var connection = api.Connect();
        await new GitHubPullRequestCommentService(connection).PostAsync(Origin, GitHubTestApi.Identity(), "Body",
            new("src/file.cs", 5, 5, "head"), CancellationToken.None);
        Assert.False(api.Requests.Last().Body.TryGetProperty("start_line", out _));
        Assert.Equal(5, api.Requests.Last().Body.GetProperty("line").GetInt32());
    }

    [Fact]
    public async Task Comments_RepliesToTheNativeRootOfAnExistingFileThread()
    {
        using var api = new GitHubTestApi { Respond = (path, body) => path.EndsWith("/comments/11", StringComparison.Ordinal)
            ? new { id = 11, in_reply_to_id = 10, pull_request_url = "https://api.github.com/repos/team/repo/pulls/42" }
            : path.EndsWith("/replies", StringComparison.Ordinal) ? new { id = 12 } : Response(path, body) };
        using var connection = api.Connect();
        var target = new CommentReferenceDto(GitHubTestApi.Identity(), CommentKind.File, "11", "10");
        var result = await new GitHubPullRequestCommentService(connection).ReplyAsync(Origin, target, "Reply", CancellationToken.None);
        var request = api.Requests.Last();
        Assert.Equal(HttpMethod.Post, request.Method);
        Assert.Equal("/repos/team/repo/pulls/42/comments/10/replies", request.Path);
        Assert.Equal("Reply", request.Body.GetProperty("body").GetString());
        Assert.Equal(target with { CommentId = "12" }, result);
    }

    [Fact]
    public async Task Comments_GeneralRepliesFailExplicitlyWithoutPostingASubstituteComment()
    {
        using var api = new GitHubTestApi();
        using var connection = api.Connect();
        var target = new CommentReferenceDto(GitHubTestApi.Identity(), CommentKind.General, "11", null);
        var error = await Assert.ThrowsAsync<PullRequestAccessException>(() =>
            new GitHubPullRequestCommentService(connection).ReplyAsync(Origin, target, "Reply", CancellationToken.None));
        Assert.Equal(PullRequestFailureKind.UnsupportedOperation, error.Kind);
        Assert.Empty(api.Requests);
    }

    [Theory]
    [InlineData(false, false)]
    [InlineData(true, false)]
    [InlineData(false, true)]
    [InlineData(true, true)]
    public async Task Comments_RejectsWritesToAnotherPullRequestOrRepository(bool inline, bool otherRepository)
    {
        using var api = new GitHubTestApi { Respond = (path, body) => path.Contains("/comments/", StringComparison.Ordinal)
            ? new { id = 10, pull_request_url = "https://api.github.com/repos/" + (otherRepository ? "other/repo/pulls/42" : "team/repo/pulls/99"),
                issue_url = "https://api.github.com/repos/" + (otherRepository ? "other/repo/issues/42" : "team/repo/issues/99") }
            : Response(path, body) };
        using var connection = api.Connect();
        var service = new GitHubPullRequestCommentService(connection);
        var reference = new CommentReferenceDto(GitHubTestApi.Identity(), inline ? CommentKind.File : CommentKind.General, "10", inline ? "10" : null);
        Assert.Equal(PullRequestFailureKind.IdentityMismatch,
            (await Assert.ThrowsAsync<PullRequestAccessException>(() => service.EditAsync(Origin, reference, "Body", CancellationToken.None))).Kind);
        Assert.Equal(PullRequestFailureKind.IdentityMismatch,
            (await Assert.ThrowsAsync<PullRequestAccessException>(() => service.DeleteAsync(Origin, reference, CancellationToken.None))).Kind);
        if (inline)
            Assert.Equal(PullRequestFailureKind.IdentityMismatch,
                (await Assert.ThrowsAsync<PullRequestAccessException>(() => service.ReplyAsync(Origin, reference, "Reply", CancellationToken.None))).Kind);
        Assert.All(api.Requests, request => Assert.Equal(HttpMethod.Get, request.Method));
    }

    [Fact]
    public async Task Comments_RejectsAReferenceToAnotherThreadWithinTheSamePullRequest()
    {
        using var api = new GitHubTestApi { Respond = (path, body) => path.EndsWith("/comments/11", StringComparison.Ordinal)
            ? new { id = 11, in_reply_to_id = 99, pull_request_url = "https://api.github.com/repos/team/repo/pulls/42" }
            : Response(path, body) };
        using var connection = api.Connect();
        var service = new GitHubPullRequestCommentService(connection);
        var reference = new CommentReferenceDto(GitHubTestApi.Identity(), CommentKind.File, "11", "10");
        Assert.Equal(PullRequestFailureKind.IdentityMismatch,
            (await Assert.ThrowsAsync<PullRequestAccessException>(() => service.ReplyAsync(Origin, reference, "Reply", CancellationToken.None))).Kind);
        Assert.All(api.Requests, request => Assert.Equal(HttpMethod.Get, request.Method));
    }

    [Theory]
    [InlineData("stale", PullRequestFailureKind.StaleRevision)]
    [InlineData("moving", PullRequestFailureKind.StaleRevision)]
    [InlineData("outside-diff", PullRequestFailureKind.UnsupportedOperation)]
    [InlineData("missing-diff", PullRequestFailureKind.UnsupportedOperation)]
    public async Task Comments_RejectsStaleOrUncommentableSourceLinesWithoutWriting(string scenario, PullRequestFailureKind expected)
    {
        using var api = new GitHubTestApi();
        var observations = 0;
        api.Respond = (path, body) =>
        {
            if (path == "/repos/team/repo/pulls/42")
            {
                observations++;
                var pull = JsonSerializer.SerializeToNode(GitHubTestApi.Pull())!;
                if (scenario == "moving" && observations > 1) pull["head"]!["sha"] = "changed";
                return pull;
            }
            if (scenario == "missing-diff" && path.Contains("/files?", StringComparison.Ordinal))
                return new[] { new { filename = "src/file.cs", status = "modified", additions = 0, deletions = 0, patch = (string?)null } };
            return Response(path, body);
        };
        using var connection = api.Connect();
        var anchor = new CommentAnchorDto("src/file.cs", scenario == "outside-diff" ? 8 : 3,
            scenario == "outside-diff" ? 8 : 5, scenario == "stale" ? "observed" : "head");
        var error = await Assert.ThrowsAsync<PullRequestAccessException>(() => new GitHubPullRequestCommentService(connection)
            .PostAsync(Origin, GitHubTestApi.Identity(), "Body", anchor, CancellationToken.None));
        Assert.Equal(expected, error.Kind);
        Assert.All(api.Requests, request => Assert.Equal(HttpMethod.Get, request.Method));
    }

    [Theory]
    [InlineData(0, 1)]
    [InlineData(3, 2)]
    public void CommentAnchors_RejectInvalidLineRanges(int start, int end) =>
        Assert.Throws<ArgumentOutOfRangeException>(() => new CommentAnchorDto("file.cs", start, end, "head"));

    [Fact]
    public async Task Comments_AcceptsNoContentOnDelete()
    {
        using var api = new GitHubTestApi();
        api.SendResponse = _ => Task.FromResult(api.Requests.Last().Method == HttpMethod.Delete
            ? new HttpResponseMessage(HttpStatusCode.NoContent)
            : new HttpResponseMessage(HttpStatusCode.OK) { Content = new StringContent(JsonSerializer.Serialize(Response(api.Requests.Last().Path, default))) });
        using var connection = api.Connect();
        var target = new CommentReferenceDto(GitHubTestApi.Identity(), CommentKind.General, "10", null);
        await new GitHubPullRequestCommentService(connection).DeleteAsync(Origin, target, CancellationToken.None);
        Assert.Single(api.Requests, request => request.Method == HttpMethod.Delete);
    }

    [Fact]
    public async Task Comments_DoesNotReplayAPostWhoseResponseWasLost()
    {
        using var api = new GitHubTestApi();
        api.SendResponse = _ => api.Requests.Last().Method == HttpMethod.Post
            ? throw new HttpRequestException("Response lost after dispatch.")
            : Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK) { Content = new StringContent(JsonSerializer.Serialize(GitHubTestApi.Pull())) });
        using var connection = api.Connect();
        var error = await Assert.ThrowsAsync<PullRequestAccessException>(() => new GitHubPullRequestCommentService(connection)
            .PostAsync(Origin, GitHubTestApi.Identity(), "Body", null, CancellationToken.None));
        Assert.Equal(PullRequestFailureKind.Unavailable, error.Kind);
        Assert.Single(api.Requests, request => request.Method == HttpMethod.Post);
    }

    private static object Response(string path, JsonElement body)
    {
        if (path == "/repos/team/repo/pulls/42") return GitHubTestApi.Pull();
        if (path.Contains("/files?", StringComparison.Ordinal))
            return new[] { new { filename = "src/file.cs", status = "modified", additions = 0, deletions = 0,
                patch = "@@ -1,5 +1,5 @@\n one\n two\n three\n four\n five" } };
        if (path is "/repos/team/repo/pulls/comments/10" or "/repos/team/repo/issues/comments/10")
            return new { id = 10, pull_request_url = "https://api.github.com/repos/team/repo/pulls/42", issue_url = "https://api.github.com/repos/team/repo/issues/42" };
        return new { id = 10 };
    }
}

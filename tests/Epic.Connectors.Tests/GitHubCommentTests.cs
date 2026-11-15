using System.Net;
using System.Text.Json;
using System.Text.Json.Nodes;
using Epic.Reviews.Contracts.Comments;
using Epic.Reviews.Contracts.PullRequests;
using Xunit;

namespace Epic.Connectors.Tests;

/// <summary>
/// Pins the GitHub comment write path: endpoints per comment kind, scope checks before a write and no replay
/// after one.
/// </summary>
[Trait("Requirement", "github-comments")]
public sealed class GitHubCommentTests
{
    private const string Origin = "https://github.com/team/repo";

    /// <summary>
    /// Sends general comments to the issue endpoints and file comments to the pull endpoints. A file comment
    /// carries commit, path, side and line range.
    /// </summary>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task Comments_PostsEditsAndDeletesBothKindsWithinTheSelectedPullRequest(bool inline)
    {
        using var api = new GitHubTestApi { Respond = Response };
        using GitHubTestConnection connection = api.Connect();
        IPullRequestCommentService service = connection.Comments;
        PullRequestLocatorDto identity = GitHubTestApi.Identity();
        CommentReferenceDto comment = await service.PostAsync(Origin, identity, "Body",
            inline ? new("/src/file.cs", 3, 5, "head") : null, CancellationToken.None);
        Assert.Equal(new(identity, inline ? CommentKind.File : CommentKind.General, "10", inline ? "10" : null), comment);
        (HttpMethod Method, string Path, JsonElement Body) post = api.Requests.Last();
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

    /// <summary>
    /// Sends only <c>line</c> for a single-line anchor and leaves <c>start_line</c> out.
    /// </summary>
    [Fact]
    public async Task Comments_SingleLineAnchorsOmitRangeFields()
    {
        using var api = new GitHubTestApi { Respond = Response };
        using GitHubTestConnection connection = api.Connect();
        await connection.Comments.PostAsync(Origin, GitHubTestApi.Identity(), "Body",
            new("src/file.cs", 5, 5, "head"), CancellationToken.None);
        Assert.False(api.Requests.Last().Body.TryGetProperty("start_line", out _));
        Assert.Equal(5, api.Requests.Last().Body.GetProperty("line").GetInt32());
    }

    /// <summary>
    /// Replies through the root comment of the file thread and returns the new comment in that thread, after
    /// reading the pull request once.
    /// </summary>
    [Fact]
    public async Task Comments_RepliesToTheNativeRootOfAnExistingFileThread()
    {
        using var api = new GitHubTestApi
        {
            Respond = (path, body) => path.EndsWith("/comments/11", StringComparison.Ordinal)
            ? new { id = 11, in_reply_to_id = 10, pull_request_url = "https://api.github.com/repos/team/repo/pulls/42" }
            : path.EndsWith("/replies", StringComparison.Ordinal) ? new { id = 12 } : Response(path, body)
        };
        using GitHubTestConnection connection = api.Connect();
        var target = new CommentReferenceDto(GitHubTestApi.Identity(), CommentKind.File, "11", "10");
        CommentReferenceDto result = await connection.Comments.ReplyAsync(Origin, target, "Reply", CancellationToken.None);
        (HttpMethod Method, string Path, JsonElement Body) request = api.Requests.Last();
        Assert.Equal(HttpMethod.Post, request.Method);
        Assert.Equal("/repos/team/repo/pulls/42/comments/10/replies", request.Path);
        Assert.Equal("Reply", request.Body.GetProperty("body").GetString());
        Assert.Equal(target with { CommentId = "12" }, result);
        Assert.Single(api.Requests, request => request.Path == "/repos/team/repo/pulls/42");
    }

    /// <summary>
    /// Refuses a reply to a general comment as unsupported and sends nothing.
    /// </summary>
    [Fact]
    public async Task Comments_GeneralRepliesFailExplicitlyWithoutPostingASubstituteComment()
    {
        using var api = new GitHubTestApi();
        using GitHubTestConnection connection = api.Connect();
        var target = new CommentReferenceDto(GitHubTestApi.Identity(), CommentKind.General, "11", null);
        PullRequestAccessException error = await Assert.ThrowsAsync<PullRequestAccessException>(() =>
            connection.Comments.ReplyAsync(Origin, target, "Reply", CancellationToken.None));
        Assert.Equal(PullRequestFailureKind.UnsupportedOperation, error.Kind);
        Assert.Empty(api.Requests);
    }

    /// <summary>
    /// Refuses edit, delete and reply with an identity mismatch when the comment belongs to another pull
    /// request or repository. Only reads were sent.
    /// </summary>
    [Theory]
    [InlineData(false, false)]
    [InlineData(true, false)]
    [InlineData(false, true)]
    [InlineData(true, true)]
    public async Task Comments_RejectsWritesToAnotherPullRequestOrRepository(bool inline, bool otherRepository)
    {
        using var api = new GitHubTestApi
        {
            Respond = (path, body) => path.Contains("/comments/", StringComparison.Ordinal)
            ? new
            {
                id = 10,
                pull_request_url = "https://api.github.com/repos/" + (otherRepository ? "other/repo/pulls/42" : "team/repo/pulls/99"),
                issue_url = "https://api.github.com/repos/" + (otherRepository ? "other/repo/issues/42" : "team/repo/issues/99")
            }
            : Response(path, body)
        };
        using GitHubTestConnection connection = api.Connect();
        IPullRequestCommentService service = connection.Comments;
        var reference = new CommentReferenceDto(GitHubTestApi.Identity(), inline ? CommentKind.File : CommentKind.General, "10", inline ? "10" : null);
        Assert.Equal(PullRequestFailureKind.IdentityMismatch,
            (await Assert.ThrowsAsync<PullRequestAccessException>(() => service.EditAsync(Origin, reference, "Body", CancellationToken.None))).Kind);
        Assert.Equal(PullRequestFailureKind.IdentityMismatch,
            (await Assert.ThrowsAsync<PullRequestAccessException>(() => service.DeleteAsync(Origin, reference, CancellationToken.None))).Kind);
        if (inline)
        {
            Assert.Equal(PullRequestFailureKind.IdentityMismatch,
                (await Assert.ThrowsAsync<PullRequestAccessException>(() => service.ReplyAsync(Origin, reference, "Reply", CancellationToken.None))).Kind);
        }

        Assert.All(api.Requests, request => Assert.Equal(HttpMethod.Get, request.Method));
    }

    /// <summary>
    /// Refuses an edit as an identity mismatch when the comment names its pull request with a relative address.
    /// </summary>
    [Fact]
    public async Task Comments_RejectsACommentWhoseParentAddressIsRelative()
    {
        using var api = new GitHubTestApi
        {
            Respond = (path, body) => path.Contains("/comments/", StringComparison.Ordinal)
                ? new { id = 10, pull_request_url = "repos/team/repo/pulls/42", issue_url = "repos/team/repo/issues/42" }
                : Response(path, body)
        };
        using GitHubTestConnection connection = api.Connect();
        var reference = new CommentReferenceDto(GitHubTestApi.Identity(), CommentKind.General, "10", null);

        PullRequestAccessException error = await Assert.ThrowsAsync<PullRequestAccessException>(() =>
            connection.Comments.EditAsync(Origin, reference, "Body", CancellationToken.None));

        Assert.Equal(PullRequestFailureKind.IdentityMismatch, error.Kind);
        Assert.All(api.Requests, request => Assert.Equal(HttpMethod.Get, request.Method));
    }

    /// <summary>
    /// Refuses a reply whose reference names another thread of the same pull request.
    /// </summary>
    [Fact]
    public async Task Comments_RejectsAReferenceToAnotherThreadWithinTheSamePullRequest()
    {
        using var api = new GitHubTestApi
        {
            Respond = (path, body) => path.EndsWith("/comments/11", StringComparison.Ordinal)
            ? new { id = 11, in_reply_to_id = 99, pull_request_url = "https://api.github.com/repos/team/repo/pulls/42" }
            : Response(path, body)
        };
        using GitHubTestConnection connection = api.Connect();
        IPullRequestCommentService service = connection.Comments;
        var reference = new CommentReferenceDto(GitHubTestApi.Identity(), CommentKind.File, "11", "10");
        Assert.Equal(PullRequestFailureKind.IdentityMismatch,
            (await Assert.ThrowsAsync<PullRequestAccessException>(() => service.ReplyAsync(Origin, reference, "Reply", CancellationToken.None))).Kind);
        Assert.All(api.Requests, request => Assert.Equal(HttpMethod.Get, request.Method));
    }

    /// <summary>
    /// Refuses a file comment on a stale or moving head (stale revision) and on lines outside the diff
    /// (unsupported). Only reads were sent.
    /// </summary>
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
                JsonNode pull = JsonSerializer.SerializeToNode(GitHubTestApi.Pull())!;
                if (scenario == "moving" && observations > 1)
                {
                    pull["head"]!["sha"] = "changed";
                }

                return pull;
            }
            if (scenario == "missing-diff" && path.Contains("/files?", StringComparison.Ordinal))
            {
                return new[] { new { filename = "src/file.cs", status = "modified", additions = 0, deletions = 0, patch = (string?)null } };
            }

            return Response(path, body);
        };
        using GitHubTestConnection connection = api.Connect();
        var anchor = new CommentAnchorDto("src/file.cs", scenario == "outside-diff" ? 8 : 3,
            scenario == "outside-diff" ? 8 : 5, scenario == "stale" ? "observed" : "head");
        PullRequestAccessException error = await Assert.ThrowsAsync<PullRequestAccessException>(() => connection.Comments
            .PostAsync(Origin, GitHubTestApi.Identity(), "Body", anchor, CancellationToken.None));
        Assert.Equal(expected, error.Kind);
        Assert.All(api.Requests, request => Assert.Equal(HttpMethod.Get, request.Method));
    }

    /// <summary>
    /// Anchors a file comment only when both ends of its range lie on the new side of one hunk. A removed
    /// line has no number on the new side.
    /// </summary>
    [Theory]
    [InlineData(1, 3, true)]
    [InlineData(21, 22, true)]
    [InlineData(3, 20, false)]
    [InlineData(4, 4, false)]
    [InlineData(23, 23, false)]
    public async Task Comments_AnchorsOnlyWithinOneHunkOfTheNewSide(int start, int end, bool commentable)
    {
        const string Patch = "@@ -1,3 +1,3 @@\n one\n-old\n+new\n three\n@@ -20,2 +20,3 @@\n twenty\n+added\n last";
        using var api = new GitHubTestApi
        {
            Respond = (path, body) => path.Contains("/files?", StringComparison.Ordinal)
                ? new[] { new { filename = "src/file.cs", status = "modified", additions = 2, deletions = 1, patch = Patch } }
                : Response(path, body)
        };
        using GitHubTestConnection connection = api.Connect();
        var anchor = new CommentAnchorDto("src/file.cs", start, end, "head");

        if (!commentable)
        {
            PullRequestAccessException error = await Assert.ThrowsAsync<PullRequestAccessException>(() =>
                connection.Comments.PostAsync(Origin, GitHubTestApi.Identity(), "Body", anchor, CancellationToken.None));
            Assert.Equal(PullRequestFailureKind.UnsupportedOperation, error.Kind);
            Assert.All(api.Requests, request => Assert.Equal(HttpMethod.Get, request.Method));
            return;
        }

        await connection.Comments.PostAsync(Origin, GitHubTestApi.Identity(), "Body", anchor, CancellationToken.None);

        (HttpMethod Method, string Path, JsonElement Body) post = Assert.Single(api.Requests, request => request.Method == HttpMethod.Post);
        Assert.Equal("/repos/team/repo/pulls/42/comments", post.Path);
        Assert.Equal(end, post.Body.GetProperty("line").GetInt32());
    }

    /// <summary>
    /// Refuses a file comment as unsupported when a hunk header of the patch cannot be read, because the line
    /// numbers of that patch are unknown.
    /// </summary>
    [Theory]
    [InlineData("@@ -1,1 +99999999999999999999,1 @@\n+line")]
    [InlineData("@@ malformed @@\n+line")]
    public async Task Comments_RejectsAnAnchorWhenAHunkHeaderCannotBeRead(string patch)
    {
        using var api = new GitHubTestApi
        {
            Respond = (path, body) => path.Contains("/files?", StringComparison.Ordinal)
                ? new[] { new { filename = "src/file.cs", status = "modified", additions = 1, deletions = 0, patch } }
                : Response(path, body)
        };
        using GitHubTestConnection connection = api.Connect();

        PullRequestAccessException error = await Assert.ThrowsAsync<PullRequestAccessException>(() =>
            connection.Comments.PostAsync(Origin, GitHubTestApi.Identity(), "Body", new("src/file.cs", 1, 1, "head"), CancellationToken.None));

        Assert.Equal(PullRequestFailureKind.UnsupportedOperation, error.Kind);
        Assert.All(api.Requests, request => Assert.Equal(HttpMethod.Get, request.Method));
    }

    /// <summary>
    /// Rejects a line range that starts below one or ends before it starts.
    /// </summary>
    [Theory]
    [InlineData(0, 1)]
    [InlineData(3, 2)]
    public void CommentAnchors_RejectInvalidLineRanges(int start, int end) =>
        Assert.Throws<ArgumentOutOfRangeException>(() => new CommentAnchorDto("file.cs", start, end, "head"));

    /// <summary>
    /// Treats an empty 204 answer to a delete as success.
    /// </summary>
    [Fact]
    public async Task Comments_AcceptsNoContentOnDelete()
    {
        using var api = new GitHubTestApi();
        api.SendResponse = _ => Task.FromResult(api.Requests.Last().Method == HttpMethod.Delete
            ? new HttpResponseMessage(HttpStatusCode.NoContent)
            : new HttpResponseMessage(HttpStatusCode.OK) { Content = new StringContent(JsonSerializer.Serialize(Response(api.Requests.Last().Path, default))) });
        using GitHubTestConnection connection = api.Connect();
        var target = new CommentReferenceDto(GitHubTestApi.Identity(), CommentKind.General, "10", null);
        await connection.Comments.DeleteAsync(Origin, target, CancellationToken.None);
        Assert.Single(api.Requests, request => request.Method == HttpMethod.Delete);
    }

    /// <summary>
    /// Reports a post with a lost response as unavailable and sends it exactly once.
    /// </summary>
    [Fact]
    public async Task Comments_DoesNotReplayAPostWhoseResponseWasLost()
    {
        using var api = new GitHubTestApi();
        api.SendResponse = _ => api.Requests.Last().Method == HttpMethod.Post
            ? throw new HttpRequestException("Response lost after dispatch.")
            : Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK) { Content = new StringContent(JsonSerializer.Serialize(GitHubTestApi.Pull())) });
        using GitHubTestConnection connection = api.Connect();
        PullRequestAccessException error = await Assert.ThrowsAsync<PullRequestAccessException>(() => connection.Comments
            .PostAsync(Origin, GitHubTestApi.Identity(), "Body", null, CancellationToken.None));
        Assert.Equal(PullRequestFailureKind.Unavailable, error.Kind);
        Assert.True(error.WriteMayHaveCompleted);
        Assert.Single(api.Requests, request => request.Method == HttpMethod.Post);
    }

    /// <summary>
    /// Sends a post exactly once when GitHub answers it with a gateway fault.
    /// </summary>
    [Fact]
    public async Task Comments_DoesNotRepeatAPostAfterAGatewayFault()
    {
        using var api = new GitHubTestApi
        {
            Respond = (path, body) => path.EndsWith("/issues/42/comments", StringComparison.Ordinal)
                ? new HttpResponseMessage(HttpStatusCode.ServiceUnavailable)
                : Response(path, body)
        };
        using GitHubTestConnection connection = api.Connect();

        PullRequestAccessException error = await Assert.ThrowsAsync<PullRequestAccessException>(() => connection.Comments
            .PostAsync(Origin, GitHubTestApi.Identity(), "Body", null, CancellationToken.None));

        Assert.Equal(PullRequestFailureKind.Unavailable, error.Kind);
        Assert.True(error.WriteMayHaveCompleted);
        Assert.Single(api.Requests, request => request.Method == HttpMethod.Post);
    }

    /// <summary>
    /// Says that GitHub accepted a post when its answer has no usable id or cannot be parsed, and does not
    /// send the post again.
    /// </summary>
    [Theory]
    [InlineData("{}")]
    [InlineData("{\"id\":0}")]
    [InlineData("not JSON")]
    public async Task Comments_ReportsAnAcceptedPostWhoseAnswerCannotBeRead(string answer)
    {
        using var api = new GitHubTestApi
        {
            Respond = (path, body) => path.EndsWith("/issues/42/comments", StringComparison.Ordinal)
                ? new HttpResponseMessage(HttpStatusCode.Created) { Content = new StringContent(answer) }
                : Response(path, body)
        };
        using GitHubTestConnection connection = api.Connect();

        PullRequestAccessException error = await Assert.ThrowsAsync<PullRequestAccessException>(() => connection.Comments
            .PostAsync(Origin, GitHubTestApi.Identity(), "Body", null, CancellationToken.None));

        Assert.Equal(PullRequestFailureKind.InvalidResponse, error.Kind);
        Assert.True(error.WriteMayHaveCompleted);
        Assert.Contains("accepted the write", error.Message, StringComparison.Ordinal);
        Assert.Single(api.Requests, request => request.Method == HttpMethod.Post);
    }

    private static object Response(string path, JsonElement body)
    {
        if (path == "/repos/team/repo/pulls/42")
        {
            return GitHubTestApi.Pull();
        }

        if (path.Contains("/files?", StringComparison.Ordinal))
        {
            return new[] { new { filename = "src/file.cs", status = "modified", additions = 0, deletions = 0,
                patch = "@@ -1,5 +1,5 @@\n one\n two\n three\n four\n five" } };
        }

        if (path is "/repos/team/repo/pulls/comments/10" or "/repos/team/repo/issues/comments/10")
        {
            return new { id = 10, pull_request_url = "https://api.github.com/repos/team/repo/pulls/42", issue_url = "https://api.github.com/repos/team/repo/issues/42" };
        }

        return new { id = 10 };
    }
}

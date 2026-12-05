using System.Net;
using System.Text.Json;
using System.Text.Json.Nodes;
using Epic.Reviews.Contracts.Comments;
using Epic.Reviews.Contracts.PullRequests;

namespace Epic.Connectors.Tests;

/// <summary>
/// Pins the GitHub comment write path: endpoints per comment kind, scope checks before a write and no replay
/// after one.
/// </summary>
[Property("Requirement", "github-comments")]
public sealed class GitHubCommentTests : IDisposable
{
    private const string Origin = "https://github.com/team/repo";
    private readonly GitHubTestApi _api = new();
    private GitHubTestConnection Sut => _api.Connect();

    public void Dispose() => _api.Dispose();

    /// <summary>
    /// Sends general comments to the issue endpoints and file comments to the pull endpoints. A file comment
    /// carries commit, path, side and line range.
    /// </summary>
    [Test]
    [Arguments(false)]
    [Arguments(true)]
    public async Task Comments_PostsEditsAndDeletesBothKindsWithinTheSelectedPullRequest(bool inline)
    {
        // Arrange
        _api.Respond = Response;
        using GitHubTestConnection connection = Sut;
        IPullRequestCommentService service = connection.Comments;
        PullRequestLocatorDto identity = GitHubTestApi.Identity();

        // Act
        CommentReferenceDto comment = await service.PostAsync(Origin, identity, "Body",
            inline ? new("/src/file.cs", 3, 5, "head") : null, CancellationToken.None);

        // Assert
        await Assert.That(comment).IsEqualTo(new(identity, inline ? CommentKind.File : CommentKind.General, "10", inline ? "10" : null));
        (HttpMethod Method, string Path, JsonElement Body) post = _api.Requests.Last();
        await Assert.That(post.Method).IsEqualTo(HttpMethod.Post);
        await Assert.That(post.Path).IsEqualTo(inline ? "/repos/team/repo/pulls/42/comments" : "/repos/team/repo/issues/42/comments");
        await Assert.That(post.Body.GetProperty("body").GetString()).IsEqualTo("Body");
        if (inline)
        {
            await Assert.That(post.Body.GetProperty("commit_id").GetString()).IsEqualTo("head");
            await Assert.That(post.Body.GetProperty("path").GetString()).IsEqualTo("src/file.cs");
            await Assert.That(post.Body.GetProperty("side").GetString()).IsEqualTo("RIGHT");
            await Assert.That(post.Body.GetProperty("start_line").GetInt32()).IsEqualTo(3);
            await Assert.That(post.Body.GetProperty("line").GetInt32()).IsEqualTo(5);
        }
        await service.EditAsync(Origin, comment, "Changed", CancellationToken.None);
        await Assert.That(_api.Requests.Last().Method).IsEqualTo(HttpMethod.Patch);
        await Assert.That(_api.Requests.Last().Body.GetProperty("body").GetString()).IsEqualTo("Changed");
        await service.DeleteAsync(Origin, comment, CancellationToken.None);
        await Assert.That(_api.Requests.Last().Method).IsEqualTo(HttpMethod.Delete);
        await Assert.That(_api.Requests.Last().Path).IsEqualTo("/repos/team/repo/" + (inline ? "pulls" : "issues") + "/comments/10");
    }

    /// <summary>
    /// Sends only <c>line</c> for a single-line anchor and leaves <c>start_line</c> out.
    /// </summary>
    [Test]
    public async Task Comments_SingleLineAnchorsOmitRangeFields()
    {
        // Arrange
        _api.Respond = Response;
        using GitHubTestConnection connection = Sut;
        await connection.Comments.PostAsync(Origin, GitHubTestApi.Identity(), "Body",
            new("src/file.cs", 5, 5, "head"), CancellationToken.None);

        // Act
        var actual = _api.Requests.Last().Body.TryGetProperty("start_line", out _);

        // Assert
        await Assert.That(actual).IsFalse();
        await Assert.That(_api.Requests.Last().Body.GetProperty("line").GetInt32()).IsEqualTo(5);
    }

    /// <summary>
    /// Replies through the root comment of the file thread and returns the new comment in that thread, after
    /// reading the pull request once.
    /// </summary>
    [Test]
    public async Task Comments_RepliesToTheNativeRootOfAnExistingFileThread()
    {
        // Arrange
        _api.Respond = (path, body) => path.EndsWith("/comments/11", StringComparison.Ordinal)
            ? new { id = 11, in_reply_to_id = 10, pull_request_url = "https://api.github.com/repos/team/repo/pulls/42" }
            : path.EndsWith("/replies", StringComparison.Ordinal) ? new { id = 12, in_reply_to_id = 10, pull_request_url = "https://api.github.com/repos/team/repo/pulls/42" } : Response(path, body);
        using GitHubTestConnection connection = Sut;
        var target = new CommentReferenceDto(GitHubTestApi.Identity(), CommentKind.File, "11", "10");
        // Act
        CommentReferenceDto result = await connection.Comments.ReplyAsync(Origin, target, "Reply", CancellationToken.None);

        // Assert
        (HttpMethod Method, string Path, JsonElement Body) request = await Assert.That(_api.Requests.Where(request => request.Method == HttpMethod.Post)).HasSingleItem();
        await Assert.That(request.Method).IsEqualTo(HttpMethod.Post);
        await Assert.That(request.Path).IsEqualTo("/repos/team/repo/pulls/42/comments/10/replies");
        await Assert.That(request.Body.GetProperty("body").GetString()).IsEqualTo("Reply");
        await Assert.That(result).IsEqualTo(target with { CommentId = "12" });
        await Assert.That(_api.Requests.Where(request => request.Path == "/repos/team/repo/pulls/42")).HasSingleItem();
    }

    /// <summary>
    /// Refuses a reply to a general comment as unsupported and sends nothing.
    /// </summary>
    [Test]
    public async Task Comments_GeneralRepliesFailExplicitlyWithoutPostingASubstituteComment()
    {
        // Arrange
        using GitHubTestConnection connection = Sut;
        var target = new CommentReferenceDto(GitHubTestApi.Identity(), CommentKind.General, "11", null);

        // Act
        Func<Task> act = () =>
            connection.Comments.ReplyAsync(Origin, target, "Reply", CancellationToken.None);

        // Assert
        PullRequestAccessException error = (await Assert.That(act).ThrowsExactly<PullRequestAccessException>())!;
        await Assert.That(error.Kind).IsEqualTo(PullRequestFailureKind.UnsupportedOperation);
        await Assert.That(_api.Requests).IsEmpty();
    }

    /// <summary>
    /// Refuses edit, delete and reply with an identity mismatch when the comment belongs to another pull
    /// request or repository. Only reads were sent.
    /// </summary>
    [Test]
    [Arguments(false, false)]
    [Arguments(true, false)]
    [Arguments(false, true)]
    [Arguments(true, true)]
    public async Task Comments_RejectsWritesToAnotherPullRequestOrRepository(bool inline, bool otherRepository)
    {
        // Arrange
        _api.Respond = (path, body) => path.Contains("/comments/", StringComparison.Ordinal)
            ? new
            {
                id = 10,
                pull_request_url = "https://api.github.com/repos/" + (otherRepository ? "other/repo/pulls/42" : "team/repo/pulls/99"),
                issue_url = "https://api.github.com/repos/" + (otherRepository ? "other/repo/issues/42" : "team/repo/issues/99")
            }
            : Response(path, body);
        using GitHubTestConnection connection = Sut;
        IPullRequestCommentService service = connection.Comments;

        // Act
        var reference = new CommentReferenceDto(GitHubTestApi.Identity(), inline ? CommentKind.File : CommentKind.General, "10", inline ? "10" : null);

        // Assert
        await Assert.That(((await Assert.That(() => service.EditAsync(Origin, reference, "Body", CancellationToken.None)).ThrowsExactly<PullRequestAccessException>())!).Kind).IsEqualTo(PullRequestFailureKind.IdentityMismatch);
        await Assert.That(((await Assert.That(() => service.DeleteAsync(Origin, reference, CancellationToken.None)).ThrowsExactly<PullRequestAccessException>())!).Kind).IsEqualTo(PullRequestFailureKind.IdentityMismatch);
        if (inline)
        {
            await Assert.That(((await Assert.That(() => service.ReplyAsync(Origin, reference, "Reply", CancellationToken.None)).ThrowsExactly<PullRequestAccessException>())!).Kind).IsEqualTo(PullRequestFailureKind.IdentityMismatch);
        }

        foreach ((HttpMethod Method, string Path, JsonElement Body) request in _api.Requests)
        {
            await Assert.That(request.Method).IsEqualTo(HttpMethod.Get);
        }
    }

    /// <summary>
    /// Refuses an edit as an identity mismatch when the comment names its pull request with a relative address.
    /// </summary>
    [Test]
    public async Task Comments_RejectsACommentWhoseParentAddressIsRelative()
    {
        // Arrange
        _api.Respond = (path, body) => path.Contains("/comments/", StringComparison.Ordinal)
                ? new { id = 10, pull_request_url = "repos/team/repo/pulls/42", issue_url = "repos/team/repo/issues/42" }
                : Response(path, body);
        using GitHubTestConnection connection = Sut;
        var reference = new CommentReferenceDto(GitHubTestApi.Identity(), CommentKind.General, "10", null);

        // Act
        Func<Task> act = () =>
            connection.Comments.EditAsync(Origin, reference, "Body", CancellationToken.None);

        // Assert
        PullRequestAccessException error = (await Assert.That(act).ThrowsExactly<PullRequestAccessException>())!;

        await Assert.That(error.Kind).IsEqualTo(PullRequestFailureKind.IdentityMismatch);
        foreach ((HttpMethod Method, string Path, JsonElement Body) request in _api.Requests)
        {
            await Assert.That(request.Method).IsEqualTo(HttpMethod.Get);
        }
    }

    /// <summary>
    /// Refuses a reply whose reference names another thread of the same pull request.
    /// </summary>
    [Test]
    public async Task Comments_RejectsAReferenceToAnotherThreadWithinTheSamePullRequest()
    {
        // Arrange
        _api.Respond = (path, body) => path.EndsWith("/comments/11", StringComparison.Ordinal)
            ? new { id = 11, in_reply_to_id = 99, pull_request_url = "https://api.github.com/repos/team/repo/pulls/42" }
            : Response(path, body);
        using GitHubTestConnection connection = Sut;
        IPullRequestCommentService service = connection.Comments;

        // Act
        var reference = new CommentReferenceDto(GitHubTestApi.Identity(), CommentKind.File, "11", "10");

        // Assert
        await Assert.That(((await Assert.That(() => service.ReplyAsync(Origin, reference, "Reply", CancellationToken.None)).ThrowsExactly<PullRequestAccessException>())!).Kind).IsEqualTo(PullRequestFailureKind.IdentityMismatch);
        foreach ((HttpMethod Method, string Path, JsonElement Body) request in _api.Requests)
        {
            await Assert.That(request.Method).IsEqualTo(HttpMethod.Get);
        }
    }

    /// <summary>
    /// Refuses a file comment on a stale or moving head (stale revision) and on lines outside the diff
    /// (unsupported). Only reads were sent.
    /// </summary>
    [Test]
    [Arguments("stale", PullRequestFailureKind.StaleRevision)]
    [Arguments("moving", PullRequestFailureKind.StaleRevision)]
    [Arguments("outside-diff", PullRequestFailureKind.UnsupportedOperation)]
    [Arguments("missing-diff", PullRequestFailureKind.UnsupportedOperation)]
    public async Task Comments_RejectsStaleOrUncommentableSourceLinesWithoutWriting(string scenario, PullRequestFailureKind expected)
    {
        // Arrange
        var observations = 0;
        _api.Respond = (path, body) =>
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
        using GitHubTestConnection connection = Sut;
        var anchor = new CommentAnchorDto("src/file.cs", scenario == "outside-diff" ? 8 : 3,
            scenario == "outside-diff" ? 8 : 5, scenario == "stale" ? "observed" : "head");

        // Act
        Func<Task> act = () => connection.Comments
            .PostAsync(Origin, GitHubTestApi.Identity(), "Body", anchor, CancellationToken.None);

        // Assert
        PullRequestAccessException error = (await Assert.That(act).ThrowsExactly<PullRequestAccessException>())!;
        await Assert.That(error.Kind).IsEqualTo(expected);
        foreach ((HttpMethod Method, string Path, JsonElement Body) request in _api.Requests)
        {
            await Assert.That(request.Method).IsEqualTo(HttpMethod.Get);
        }
    }

    /// <summary>
    /// Anchors a file comment only when both ends of its range lie on the new side of one hunk. A removed
    /// line has no number on the new side.
    /// </summary>
    [Test]
    [Arguments(1, 3, true)]
    [Arguments(21, 22, true)]
    [Arguments(3, 20, false)]
    [Arguments(4, 4, false)]
    [Arguments(23, 23, false)]
    public async Task Comments_AnchorsOnlyWithinOneHunkOfTheNewSide(int start, int end, bool commentable)
    {
        // Arrange
        const string Patch = "@@ -1,3 +1,3 @@\n one\n-old\n+new\n three\n@@ -20,2 +20,3 @@\n twenty\n+added\n last";
        _api.Respond = (path, body) => path.Contains("/files?", StringComparison.Ordinal)
                ? new[] { new { filename = "src/file.cs", status = "modified", additions = 2, deletions = 1, patch = Patch } }
                : Response(path, body);
        using GitHubTestConnection connection = Sut;

        // Act
        var anchor = new CommentAnchorDto("src/file.cs", start, end, "head");

        // Assert
        if (!commentable)
        {
            PullRequestAccessException error = (await Assert.That(() =>
                connection.Comments.PostAsync(Origin, GitHubTestApi.Identity(), "Body", anchor, CancellationToken.None)).ThrowsExactly<PullRequestAccessException>())!;
            await Assert.That(error.Kind).IsEqualTo(PullRequestFailureKind.UnsupportedOperation);
            foreach ((HttpMethod Method, string Path, JsonElement Body) request in _api.Requests)
            {
                await Assert.That(request.Method).IsEqualTo(HttpMethod.Get);
            }
            return;
        }

        await connection.Comments.PostAsync(Origin, GitHubTestApi.Identity(), "Body", anchor, CancellationToken.None);

        (HttpMethod Method, string Path, JsonElement Body) post = await Assert.That(_api.Requests.Where(request => request.Method == HttpMethod.Post)).HasSingleItem();
        await Assert.That(post.Path).IsEqualTo("/repos/team/repo/pulls/42/comments");
        await Assert.That(post.Body.GetProperty("line").GetInt32()).IsEqualTo(end);
    }

    /// <summary>
    /// Refuses a file comment as unsupported when a hunk header of the patch cannot be read, because the line
    /// numbers of that patch are unknown.
    /// </summary>
    [Test]
    [Arguments("@@ -1,1 +99999999999999999999,1 @@\n+line")]
    [Arguments("@@ malformed @@\n+line")]
    public async Task Comments_RejectsAnAnchorWhenAHunkHeaderCannotBeRead(string patch)
    {
        // Arrange
        _api.Respond = (path, body) => path.Contains("/files?", StringComparison.Ordinal)
                ? new[] { new { filename = "src/file.cs", status = "modified", additions = 1, deletions = 0, patch } }
                : Response(path, body);
        using GitHubTestConnection connection = Sut;

        // Act
        Func<Task> act = () =>
            connection.Comments.PostAsync(Origin, GitHubTestApi.Identity(), "Body", new("src/file.cs", 1, 1, "head"), CancellationToken.None);

        // Assert
        PullRequestAccessException error = (await Assert.That(act).ThrowsExactly<PullRequestAccessException>())!;

        await Assert.That(error.Kind).IsEqualTo(PullRequestFailureKind.UnsupportedOperation);
        foreach ((HttpMethod Method, string Path, JsonElement Body) request in _api.Requests)
        {
            await Assert.That(request.Method).IsEqualTo(HttpMethod.Get);
        }
    }

    /// <summary>
    /// Rejects a line range that starts below one or ends before it starts.
    /// </summary>
    [Test]
    [Arguments(0, 1)]
    [Arguments(3, 2)]
    public async Task CommentAnchors_RejectInvalidLineRanges(int start, int end)
    {
        // Arrange

        // Act
        Func<CommentAnchorDto> act = () => new CommentAnchorDto("file.cs", start, end, "head");

        // Assert
        await Assert.That(act).ThrowsExactly<ArgumentOutOfRangeException>();
    }

    /// <summary>
    /// Treats an empty 204 answer to a delete as success.
    /// </summary>
    [Test]
    public async Task Comments_AcceptsNoContentOnDelete()
    {
        // Arrange
        _api.SendResponse = _ => Task.FromResult(_api.Requests.Last().Method == HttpMethod.Delete
            ? new HttpResponseMessage(HttpStatusCode.NoContent)
            : new HttpResponseMessage(HttpStatusCode.OK) { Content = new StringContent(JsonSerializer.Serialize(Response(_api.Requests.Last().Path, default))) });
        using GitHubTestConnection connection = Sut;
        var target = new CommentReferenceDto(GitHubTestApi.Identity(), CommentKind.General, "10", null);
        await connection.Comments.DeleteAsync(Origin, target, CancellationToken.None);

        // Act
        IEnumerable<(HttpMethod Method, string Path, JsonElement Body)> actual = _api.Requests.Where(request => request.Method == HttpMethod.Delete);

        // Assert
        await Assert.That(actual).HasSingleItem();
    }

    /// <summary>
    /// Reports a post with a lost response as unavailable and sends it exactly once.
    /// </summary>
    [Test]
    public async Task Comments_DoesNotReplayAPostWhoseResponseWasLost()
    {
        // Arrange
        _api.SendResponse = _ => _api.Requests.Last().Method == HttpMethod.Post
            ? throw new HttpRequestException("Response lost after dispatch.")
            : Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK) { Content = new StringContent(JsonSerializer.Serialize(GitHubTestApi.Pull())) });
        using GitHubTestConnection connection = Sut;

        // Act
        Func<Task> act = () => connection.Comments
            .PostAsync(Origin, GitHubTestApi.Identity(), "Body", null, CancellationToken.None);

        // Assert
        PullRequestAccessException error = (await Assert.That(act).ThrowsExactly<PullRequestAccessException>())!;
        await Assert.That(error.Kind).IsEqualTo(PullRequestFailureKind.Unavailable);
        await Assert.That(error.WriteMayHaveCompleted).IsTrue();
        await Assert.That(_api.Requests.Where(request => request.Method == HttpMethod.Post)).HasSingleItem();
    }

    /// <summary>
    /// Sends a post exactly once when GitHub answers it with a gateway fault.
    /// </summary>
    [Test]
    public async Task Comments_DoesNotRepeatAPostAfterAGatewayFault()
    {
        // Arrange
        _api.Respond = (path, body) => path.EndsWith("/issues/42/comments", StringComparison.Ordinal)
                ? new HttpResponseMessage(HttpStatusCode.ServiceUnavailable)
                : Response(path, body);
        using GitHubTestConnection connection = Sut;

        // Act
        Func<Task> act = () => connection.Comments
            .PostAsync(Origin, GitHubTestApi.Identity(), "Body", null, CancellationToken.None);

        // Assert
        PullRequestAccessException error = (await Assert.That(act).ThrowsExactly<PullRequestAccessException>())!;

        await Assert.That(error.Kind).IsEqualTo(PullRequestFailureKind.Unavailable);
        await Assert.That(error.WriteMayHaveCompleted).IsTrue();
        await Assert.That(_api.Requests.Where(request => request.Method == HttpMethod.Post)).HasSingleItem();
    }

    /// <summary>
    /// Preserves write uncertainty when GitHub acknowledges a post without confirming its identity and destination.
    /// </summary>
    [Test]
    [Arguments("{}")]
    [Arguments("{\"id\":0}")]
    [Arguments("{\"id\":10}")]
    [Arguments("{\"id\":10,\"issue_url\":\"https://api.github.com/repos/team/repo/issues/43\"}")]
    [Arguments("not JSON")]
    public async Task Comments_ReportsAnAcceptedPostWhoseAnswerCannotBeRead(string answer)
    {
        // Arrange
        _api.Respond = (path, body) => path.EndsWith("/issues/42/comments", StringComparison.Ordinal)
                ? new HttpResponseMessage(HttpStatusCode.Created) { Content = new StringContent(answer) }
                : Response(path, body);
        using GitHubTestConnection connection = Sut;

        // Act
        Func<Task> act = () => connection.Comments
            .PostAsync(Origin, GitHubTestApi.Identity(), "Body", null, CancellationToken.None);

        // Assert
        PullRequestAccessException error = (await Assert.That(act).ThrowsExactly<PullRequestAccessException>())!;

        await Assert.That(error.Kind).IsEqualTo(PullRequestFailureKind.InvalidResponse);
        await Assert.That(error.WriteMayHaveCompleted).IsTrue();
        await Assert.That(error.Message).Contains("accepted the write", StringComparison.Ordinal);
        await Assert.That(_api.Requests.Where(request => request.Method == HttpMethod.Post)).HasSingleItem();
    }

    /// <summary>
    /// Leaves a native reply unconfirmed when the acknowledgement identifies another thread.
    /// </summary>
    [Test]
    public async Task ReplyAsync_AcknowledgementNamesAnotherThread_ReportsUncertainWrite()
    {
        const string writePath = "/repos/team/repo/pulls/42/comments/10/replies";
        _api.Respond = (path, body) => path == writePath
            ? new { id = 12, in_reply_to_id = 99, pull_request_url = "https://api.github.com/repos/team/repo/pulls/42" }
            : Response(path, body);
        using GitHubTestConnection connection = Sut;
        var target = new CommentReferenceDto(GitHubTestApi.Identity(), CommentKind.File, "10", "10");

        Func<Task> act = () => connection.Comments.ReplyAsync(Origin, target, "Reply", CancellationToken.None);

        PullRequestAccessException error = (await Assert.That(act).ThrowsExactly<PullRequestAccessException>())!;
        await Assert.That(error.Kind).IsEqualTo(PullRequestFailureKind.InvalidResponse);
        await Assert.That(error.WriteMayHaveCompleted).IsTrue();
        (HttpMethod Method, string Path, JsonElement Body) request = await Assert.That(_api.Requests.Where(request => request.Method == HttpMethod.Post)).HasSingleItem();
        await Assert.That(request.Path).IsEqualTo(writePath);
        await Assert.That(request.Body.GetProperty("body").GetString()).IsEqualTo("Reply");
    }

    /// <summary>
    /// Leaves an edit unconfirmed when the provider acknowledgement identifies another comment.
    /// </summary>
    [Test]
    public async Task EditAsync_AcknowledgementNamesAnotherComment_ReportsUncertainWrite()
    {
        const string writePath = "/repos/team/repo/issues/comments/10";
        _api.Respond = (path, body) => path == writePath && _api.Requests.Last().Method == HttpMethod.Patch
            ? new { id = 12, issue_url = "https://api.github.com/repos/team/repo/issues/42" }
            : Response(path, body);
        using GitHubTestConnection connection = Sut;
        var target = new CommentReferenceDto(GitHubTestApi.Identity(), CommentKind.General, "10", null);

        Func<Task> act = () => connection.Comments.EditAsync(Origin, target, "Changed", CancellationToken.None);

        PullRequestAccessException error = (await Assert.That(act).ThrowsExactly<PullRequestAccessException>())!;
        await Assert.That(error.Kind).IsEqualTo(PullRequestFailureKind.InvalidResponse);
        await Assert.That(error.WriteMayHaveCompleted).IsTrue();
        (HttpMethod Method, string Path, JsonElement Body) request = await Assert.That(_api.Requests.Where(request => request.Method == HttpMethod.Patch)).HasSingleItem();
        await Assert.That(request.Path).IsEqualTo(writePath);
        await Assert.That(request.Body.GetProperty("body").GetString()).IsEqualTo("Changed");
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

        return new { id = 10, pull_request_url = "https://api.github.com/repos/team/repo/pulls/42", issue_url = "https://api.github.com/repos/team/repo/issues/42" };
    }
}

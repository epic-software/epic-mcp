using Epic.Connectors.Ado;
using Epic.Connectors.Ado.Comments;
using Epic.Reviews.Contracts.Comments;
using Epic.Reviews.Contracts.PullRequests;
using Microsoft.TeamFoundation.SourceControl.WebApi;
using Xunit;

namespace Epic.Connectors.Tests;

/// <summary>
/// Pins the Azure DevOps comment write path: scope, anchoring, receipts and the checks that run before a write
/// leaves.
/// </summary>
[Trait("Requirement", "ado-pull-request-adapters")]
public sealed class AdoPullRequestCommentTests
{
    /// <summary>
    /// Posts, replies, edits and deletes within the thread the provider assigned. A file comment carries its
    /// path, line range and change tracking id.
    /// </summary>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task Comments_PostReplyEditAndDeletePreserveNativeScope(bool inline)
    {
        using var api = new AdoTestApi();
        using var cancellation = new CancellationTokenSource();
        api.Signal = cancellation.Token;
        IPullRequestCommentService service = api.CreateComments();

        CommentReferenceDto posted = await service.PostAsync(
            AdoTestApi.Origin, AdoTestApi.Identity, "Body",
            inline ? new("src/file.cs", 2, 4, "head") : null, cancellation.Token);

        Assert.Equal(new(AdoTestApi.Identity, inline ? CommentKind.File : CommentKind.General, "7", "10"), posted);
        GitPullRequestCommentThread request = Assert.Single(api.Git.CreatedThreads);
        Assert.Equal("Body", Assert.Single(request.Comments).Content);
        if (inline)
        {
            Assert.Equal(81, request.PullRequestThreadContext.ChangeTrackingId);
            Assert.Equal(3, request.PullRequestThreadContext.IterationContext.SecondComparingIteration);
            Assert.Equal("/src/file.cs", request.ThreadContext.FilePath);
            Assert.Equal(2, request.ThreadContext.RightFileStart.Line);
            Assert.Equal(4, request.ThreadContext.RightFileEnd.Line);
        }
        else
        {
            Assert.Null(request.PullRequestThreadContext);
            Assert.Null(request.ThreadContext);
        }

        CommentReferenceDto reply = await service.ReplyAsync(AdoTestApi.Origin, posted, "Reply", cancellation.Token);
        Assert.Equal(posted with { CommentId = "8" }, reply);
        Assert.Equal(7, Assert.Single(api.Git.CreatedComments).ParentCommentId);

        await service.EditAsync(AdoTestApi.Origin, reply, "Changed", cancellation.Token);
        Assert.Equal((10, 8), (Assert.Single(api.Git.UpdatedComments).ThreadId, api.Git.UpdatedComments[0].CommentId));
        Assert.Equal("Changed", api.Git.UpdatedComments[0].Comment.Content);
        await service.DeleteAsync(AdoTestApi.Origin, reply, cancellation.Token);
        Assert.Equal((10, 8), Assert.Single(api.Git.DeletedComments));
        Assert.Equal(4, api.Connections.Count);
        Assert.All(api.Connections, connection =>
        {
            Assert.True(connection.IsDisposed);
            Assert.Equal(typeof(GitHttpClient), Assert.Single(connection.Clients));
        });
        Assert.Equal(4, api.TokenReads);
    }

    /// <summary>
    /// Accepts the repository GUID in D, N and B format and returns references in canonical form.
    /// </summary>
    [Theory]
    [InlineData("D")]
    [InlineData("N")]
    [InlineData("B")]
    public async Task Comments_CanonicalizeEquivalentRepositoryAndRequestEncodings(string guidFormat)
    {
        using var api = new AdoTestApi();
        var identity = new PullRequestLocatorDto(
            new("ado", "https://example.visualstudio.com",
                AdoTestApi.RepositoryId.ToString(guidFormat).ToUpperInvariant()), "number:00042");

        CommentReferenceDto posted = await api.CreateComments().PostAsync(
            AdoTestApi.Origin, identity, "Body", null, CancellationToken.None);
        CommentReferenceDto reply = await api.CreateComments().ReplyAsync(
            AdoTestApi.Origin, posted with { PullRequest = identity, ThreadId = "0010", CommentId = "0007" },
            "Reply", CancellationToken.None);

        Assert.Equal(AdoTestApi.Identity, posted.PullRequest);
        Assert.Equal(new(AdoTestApi.Identity, CommentKind.General, "8", "10"), reply);
    }

    /// <summary>
    /// Finds the change tracking id of a file that sits on the second page of iteration changes.
    /// </summary>
    [Fact]
    public async Task Post_ResolvesChangeTrackingAcrossIterationPages()
    {
        using var api = new AdoTestApi();
        api.Git.ReadChanges = skip => new GitPullRequestIterationChanges
        {
            ChangeEntries =
            [
                new GitPullRequestChange
                {
                    ChangeTrackingId = skip is null ? 1 : 81,
                    ChangeType = VersionControlChangeType.Rename,
                    OriginalPath = "/old.cs",
                    Item = new GitItem { Path = skip is null ? "/other.cs" : "/src/file.cs" }
                }
            ],
            NextTop = skip is null ? 1 : 0,
            NextSkip = skip is null ? 1 : 0
        };

        await api.CreateComments().PostAsync(
            AdoTestApi.Origin, AdoTestApi.Identity, "Body", new("src/file.cs", 2, 4, "head"), CancellationToken.None);

        Assert.Equal(81, Assert.Single(api.Git.CreatedThreads).PullRequestThreadContext.ChangeTrackingId);
        Assert.Equal(2, api.Git.ChangeRequests.Count);
        Assert.All(api.Git.ChangeRequests, request =>
        {
            Assert.Equal(3, request.IterationId);
            Assert.Equal(0, request.BaseIterationId);
        });
        Assert.Equal(1, api.Git.ChangeRequests[1].Skip);
    }

    /// <summary>
    /// Refuses a file comment as a stale revision when summary or iteration no longer match the anchored
    /// commit, or no iteration exists. Nothing is posted.
    /// </summary>
    [Theory]
    [InlineData("summary")]
    [InlineData("iteration")]
    [InlineData("missing")]
    public async Task Post_RejectsStaleSourceBeforeDispatch(string change)
    {
        using var api = new AdoTestApi();
        api.Git.SourceHead = change == "summary" ? "changed" : "head";
        api.Git.IterationHead = change == "iteration" ? "changed" : "head";
        api.Git.EmptyIterations = change == "missing";

        PullRequestAccessException failure = await Assert.ThrowsAsync<PullRequestAccessException>(() =>
            api.CreateComments().PostAsync(
                AdoTestApi.Origin, AdoTestApi.Identity, "Body", new("src/file.cs", 2, 4, "head"), CancellationToken.None));

        Assert.Equal(PullRequestFailureKind.StaleRevision, failure.Kind);
        Assert.Empty(api.Git.CreatedThreads);
        Assert.True(Assert.Single(api.Connections).IsDisposed);
    }

    /// <summary>
    /// Refuses a file comment when the file is missing or deleted in the iteration (validation) or the change
    /// list is malformed (invalid response). Nothing is posted.
    /// </summary>
    [Theory]
    [InlineData("missing", PullRequestFailureKind.Validation)]
    [InlineData("deleted", PullRequestFailureKind.Validation)]
    [InlineData("tracking", PullRequestFailureKind.InvalidResponse)]
    [InlineData("duplicate", PullRequestFailureKind.InvalidResponse)]
    [InlineData("continuation", PullRequestFailureKind.InvalidResponse)]
    [InlineData("entries", PullRequestFailureKind.InvalidResponse)]
    [InlineData("entry", PullRequestFailureKind.InvalidResponse)]
    [InlineData("page", PullRequestFailureKind.InvalidResponse)]
    public async Task Post_RejectsUnresolvableOrMalformedChangesBeforeDispatch(string shape, PullRequestFailureKind expected)
    {
        using var api = new AdoTestApi();
        api.Git.ReadChanges = skip =>
        {
            if (shape == "page")
            {
                return null!;
            }

            var change = new GitPullRequestChange
            {
                ChangeTrackingId = shape == "tracking" ? 0 : 81,
                ChangeType = shape == "deleted" ? VersionControlChangeType.Delete : VersionControlChangeType.Edit,
                Item = new GitItem { Path = shape == "missing" ? "/other.cs" : "/src/file.cs" }
            };
            return new GitPullRequestIterationChanges
            {
                ChangeEntries = shape == "entries" ? null! : shape == "entry" ? [null!] : shape == "duplicate" ? [change, change] : [change],
                NextTop = shape == "continuation" ? 1 : 0,
                NextSkip = 0
            };
        };

        PullRequestAccessException failure = await Assert.ThrowsAsync<PullRequestAccessException>(() =>
            api.CreateComments().PostAsync(
                AdoTestApi.Origin, AdoTestApi.Identity, "Body", new("src/file.cs", 2, 4, "head"), CancellationToken.None));

        Assert.Equal(expected, failure.Kind);
        Assert.Empty(api.Git.CreatedThreads);
    }

    /// <summary>
    /// Refuses an iteration id that is missing, zero or above 32767.
    /// </summary>
    [Theory]
    [InlineData(null)]
    [InlineData(0)]
    [InlineData(32768)]
    public async Task Post_RejectsUnrepresentableIterationBeforeDispatch(int? iterationId)
    {
        using var api = new AdoTestApi();
        api.Git.IterationId = iterationId;

        PullRequestAccessException failure = await Assert.ThrowsAsync<PullRequestAccessException>(() =>
            api.CreateComments().PostAsync(
                AdoTestApi.Origin, AdoTestApi.Identity, "Body", new("src/file.cs", 2, 4, "head"), CancellationToken.None));

        Assert.Equal(PullRequestFailureKind.InvalidResponse, failure.Kind);
        Assert.Empty(api.Git.CreatedThreads);
    }

    /// <summary>
    /// Reports a malformed post receipt as an invalid response, says the write may have completed and sends it
    /// once.
    /// </summary>
    [Theory]
    [InlineData("thread")]
    [InlineData("thread-id")]
    [InlineData("deleted-thread")]
    [InlineData("comments")]
    [InlineData("empty")]
    [InlineData("multiple")]
    [InlineData("comment")]
    [InlineData("comment-id")]
    [InlineData("deleted-comment")]
    [InlineData("system-comment")]
    [InlineData("kind")]
    public async Task Post_RejectsMalformedReceiptWithoutReplayingWrite(string shape)
    {
        using var api = new AdoTestApi();
        api.Git.ThreadResponse = thread =>
        {
            switch (shape)
            {
                case "thread":
                    return null!;
                case "thread-id":
                    thread.Id = 0;
                    break;
                case "deleted-thread":
                    thread.IsDeleted = true;
                    break;
                case "comments":
                    thread.Comments = null!;
                    break;
                case "empty":
                    thread.Comments = [];
                    break;
                case "multiple":
                    thread.Comments.Add(new Comment { Id = 8, CommentType = CommentType.Text });
                    break;
                case "comment":
                    thread.Comments = [null!];
                    break;
                case "comment-id":
                    thread.Comments[0].Id = 0;
                    break;
                case "deleted-comment":
                    thread.Comments[0].IsDeleted = true;
                    break;
                case "system-comment":
                    thread.Comments[0].CommentType = CommentType.System;
                    break;
                case "kind":
                    thread.ThreadContext = new();
                    break;
            }

            return thread;
        };

        PullRequestAccessException failure = await Assert.ThrowsAsync<PullRequestAccessException>(() =>
            api.CreateComments().PostAsync(AdoTestApi.Origin, AdoTestApi.Identity, "Body", null, CancellationToken.None));

        Assert.Equal(PullRequestFailureKind.InvalidResponse, failure.Kind);
        Assert.True(failure.WriteMayHaveCompleted);
        Assert.Contains("may have completed", failure.Message);
        Assert.Single(api.Git.CreatedThreads);
        Assert.True(Assert.Single(api.Connections).IsDisposed);
    }

    /// <summary>
    /// Reports a malformed reply receipt as an invalid response, says the write may have completed and sends it
    /// once.
    /// </summary>
    [Theory]
    [InlineData("null")]
    [InlineData("id")]
    [InlineData("deleted")]
    [InlineData("system")]
    [InlineData("parent")]
    [InlineData("target")]
    public async Task Reply_RejectsMalformedReceiptWithoutReplayingWrite(string shape)
    {
        using var api = new AdoTestApi();
        api.Git.ReplyResponse = comment =>
        {
            switch (shape)
            {
                case "null":
                    return null!;
                case "id":
                    comment.Id = 0;
                    break;
                case "deleted":
                    comment.IsDeleted = true;
                    break;
                case "system":
                    comment.CommentType = CommentType.System;
                    break;
                case "parent":
                    comment.ParentCommentId = 99;
                    break;
                case "target":
                    comment.Id = 7;
                    break;
            }

            return comment;
        };

        PullRequestAccessException failure = await Assert.ThrowsAsync<PullRequestAccessException>(() =>
            api.CreateComments().ReplyAsync(AdoTestApi.Origin, Target(), "Reply", CancellationToken.None));

        Assert.Equal(PullRequestFailureKind.InvalidResponse, failure.Kind);
        Assert.True(failure.WriteMayHaveCompleted);
        Assert.Contains("may have completed", failure.Message);
        Assert.Single(api.Git.CreatedComments);
    }

    /// <summary>
    /// Reports an edit receipt that names another comment as an invalid response, after a single update.
    /// </summary>
    [Fact]
    public async Task Edit_RejectsAnotherCommentInWriteReceipt()
    {
        using var api = new AdoTestApi();
        api.Git.EditResponse = comment =>
        {
            comment.Id = 99;
            return comment;
        };

        PullRequestAccessException failure = await Assert.ThrowsAsync<PullRequestAccessException>(() =>
            api.CreateComments().EditAsync(AdoTestApi.Origin, Target(), "Edit", CancellationToken.None));

        Assert.Equal(PullRequestFailureKind.InvalidResponse, failure.Kind);
        Assert.True(failure.WriteMayHaveCompleted);
        Assert.Contains("may have completed", failure.Message);
        Assert.Single(api.Git.UpdatedComments);
    }

    /// <summary>
    /// Refuses reply, edit and delete with an identity mismatch when the target sits in another repository,
    /// request or thread, or is missing, deleted, of another kind or system-authored.
    /// </summary>
    [Theory]
    [InlineData("reply")]
    [InlineData("edit")]
    [InlineData("delete")]
    public async Task ExistingComments_RejectWrongScopeOrUnavailableTargetBeforeWrite(string operation)
    {
        foreach (string mismatch in new[] { "repository", "pull-request", "thread", "missing", "deleted", "kind", "system" })
        {
            using var api = new AdoTestApi();
            switch (mismatch)
            {
                case "repository":
                    api.Git.ReturnedRepositoryId = Guid.NewGuid();
                    break;
                case "pull-request":
                    api.Git.ReturnedNumber = 43;
                    break;
                case "thread":
                    api.Git.Thread.Id = 11;
                    break;
                case "missing":
                    api.Git.Thread.Comments = [];
                    break;
                case "deleted":
                    api.Git.Thread.Comments[0].IsDeleted = true;
                    break;
                case "kind":
                    api.Git.Thread.ThreadContext = new();
                    break;
                case "system":
                    api.Git.Thread.Comments[0].CommentType = CommentType.System;
                    break;
            }

            IPullRequestCommentService service = api.CreateComments();
            PullRequestAccessException failure = await Assert.ThrowsAsync<PullRequestAccessException>(() =>
                operation switch
                {
                    "reply" => service.ReplyAsync(AdoTestApi.Origin, Target(), "Reply", CancellationToken.None),
                    "edit" => service.EditAsync(AdoTestApi.Origin, Target(), "Edit", CancellationToken.None),
                    _ => service.DeleteAsync(AdoTestApi.Origin, Target(), CancellationToken.None)
                });

            Assert.Equal(PullRequestFailureKind.IdentityMismatch, failure.Kind);
            Assert.Empty(api.Git.CreatedComments);
            Assert.Empty(api.Git.UpdatedComments);
            Assert.Empty(api.Git.DeletedComments);
        }
    }

    /// <summary>
    /// Rejects a malformed comment reference as an argument error, before settings or the token are read.
    /// </summary>
    [Theory]
    [InlineData("kind")]
    [InlineData("thread")]
    [InlineData("comment")]
    [InlineData("range")]
    public async Task ExistingComments_RejectInvalidNativeReferencesBeforeSettings(string shape)
    {
        using var api = new AdoTestApi();
        CommentReferenceDto target = Target() with
        {
            Kind = shape == "kind" ? (CommentKind)99 : CommentKind.General,
            ThreadId = shape == "thread" ? "0" : "10",
            CommentId = shape == "comment" ? "0" : shape == "range" ? "32768" : "7"
        };

        await Assert.ThrowsAsync<ArgumentException>(() =>
            api.CreateComments().ReplyAsync(AdoTestApi.Origin, target, "Reply", CancellationToken.None));
        Assert.Equal(0, api.SettingsReads);
        Assert.Equal(0, api.TokenReads);
    }

    /// <summary>
    /// Rejects null, empty or blank content for post, reply and edit as an argument error, before settings or
    /// the token are read.
    /// </summary>
    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData(" ")]
    public async Task Comments_RejectInvalidContentBeforeSettings(string? content)
    {
        using var api = new AdoTestApi();
        IPullRequestCommentService service = api.CreateComments();

        await Assert.ThrowsAnyAsync<ArgumentException>(() =>
            service.PostAsync(AdoTestApi.Origin, AdoTestApi.Identity, content!, null, CancellationToken.None));
        await Assert.ThrowsAnyAsync<ArgumentException>(() =>
            service.ReplyAsync(AdoTestApi.Origin, Target(), content!, CancellationToken.None));
        await Assert.ThrowsAnyAsync<ArgumentException>(() =>
            service.EditAsync(AdoTestApi.Origin, Target(), content!, CancellationToken.None));

        Assert.Equal(0, api.SettingsReads);
        Assert.Equal(0, api.TokenReads);
    }

    private static CommentReferenceDto Target() => new(AdoTestApi.Identity, CommentKind.General, "7", "10");
}

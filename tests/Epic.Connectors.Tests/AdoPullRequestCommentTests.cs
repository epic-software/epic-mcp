using Epic.Connectors.Ado;
using Epic.Connectors.Ado.Comments;
using Epic.Reviews.Contracts.Comments;
using Epic.Reviews.Contracts.PullRequests;
using Microsoft.TeamFoundation.SourceControl.WebApi;

namespace Epic.Connectors.Tests;

/// <summary>
/// Pins the Azure DevOps comment write path: scope, anchoring, receipts and the checks that run before a write
/// leaves.
/// </summary>
[Property("Requirement", "ado-pull-request-adapters")]
public sealed class AdoPullRequestCommentTests : IDisposable
{
    private readonly AdoTestApi _api = new();
    private IPullRequestCommentService Sut => _api.CreateComments();
    public void Dispose() => _api.Dispose();

    /// <summary>
    /// Posts, replies, edits and deletes within the thread the provider assigned. A file comment carries its
    /// path, line range and change tracking id.
    /// </summary>
    [Test]
    [Arguments(false)]
    [Arguments(true)]
    public async Task Comments_PostReplyEditAndDeletePreserveNativeScope(bool inline)
    {
        // Arrange
        using var cancellation = new CancellationTokenSource();
        _api.Signal = cancellation.Token;
        IPullRequestCommentService service = Sut;

        // Act
        CommentReferenceDto posted = await service.PostAsync(
            AdoTestApi.Origin, AdoTestApi.Identity, "Body",
            inline ? new("src/file.cs", 2, 4, "head") : null, cancellation.Token);

        // Assert
        await Assert.That(posted).IsEqualTo(new(AdoTestApi.Identity, inline ? CommentKind.File : CommentKind.General, "7", "10"));
        GitPullRequestCommentThread request = await Assert.That(_api.Git.CreatedThreads).HasSingleItem();
        await Assert.That((request.Comments.Single()).Content).IsEqualTo("Body");
        if (inline)
        {
            await Assert.That(request.PullRequestThreadContext.ChangeTrackingId).IsEqualTo(81);
            await Assert.That(request.PullRequestThreadContext.IterationContext.SecondComparingIteration).IsEqualTo(3);
            await Assert.That(request.ThreadContext.FilePath).IsEqualTo("/src/file.cs");
            await Assert.That(request.ThreadContext.RightFileStart.Line).IsEqualTo(2);
            await Assert.That(request.ThreadContext.RightFileEnd.Line).IsEqualTo(4);
        }
        else
        {
            await Assert.That(request.PullRequestThreadContext).IsNull();
            await Assert.That(request.ThreadContext).IsNull();
        }

        CommentReferenceDto reply = await service.ReplyAsync(AdoTestApi.Origin, posted, "Reply", cancellation.Token);
        await Assert.That(reply).IsEqualTo(posted with { CommentId = "8" });
        await Assert.That((_api.Git.CreatedComments.Single()).ParentCommentId).IsEqualTo(7);

        await service.EditAsync(AdoTestApi.Origin, reply, "Changed", cancellation.Token);
        await Assert.That(((_api.Git.UpdatedComments.Single()).ThreadId, _api.Git.UpdatedComments[0].CommentId)).IsEqualTo((10, 8));
        await Assert.That(_api.Git.UpdatedComments[0].Comment.Content).IsEqualTo("Changed");
        await service.DeleteAsync(AdoTestApi.Origin, reply, cancellation.Token);
        await Assert.That(_api.Git.DeletedComments.Single()).IsEqualTo((10, 8));
        await Assert.That(_api.Connections.Count).IsEqualTo(4);
        foreach (AdoTestApi.Connection connection in _api.Connections)
        {
            await Assert.That(connection.IsDisposed).IsTrue();
            await Assert.That(connection.Clients.Single()).IsEqualTo(typeof(GitHttpClient));
        }
        await Assert.That(_api.TokenReads).IsEqualTo(4);
    }

    /// <summary>
    /// Accepts the repository GUID in D, N and B format and returns references in canonical form.
    /// </summary>
    [Test]
    [Arguments("D")]
    [Arguments("N")]
    [Arguments("B")]
    public async Task Comments_CanonicalizeEquivalentRepositoryAndRequestEncodings(string guidFormat)
    {
        // Arrange
        var identity = new PullRequestLocatorDto(
            new("ado", "https://example.visualstudio.com",
                AdoTestApi.RepositoryId.ToString(guidFormat).ToUpperInvariant()), "number:00042");

        CommentReferenceDto posted = await Sut.PostAsync(
            AdoTestApi.Origin, identity, "Body", null, CancellationToken.None);

        // Act
        CommentReferenceDto reply = await Sut.ReplyAsync(
            AdoTestApi.Origin, posted with { PullRequest = identity, ThreadId = "0010", CommentId = "0007" },
            "Reply", CancellationToken.None);

        // Assert
        await Assert.That(posted.PullRequest).IsEqualTo(AdoTestApi.Identity);
        await Assert.That(reply).IsEqualTo(new(AdoTestApi.Identity, CommentKind.General, "8", "10"));
    }

    /// <summary>
    /// Matches equivalent locator spellings without reading credentials or dispatching a request.
    /// </summary>
    [Test]
    [Arguments("number:42", true)]
    [Arguments("number:43", false)]
    [Arguments("unusable", false)]
    public async Task MatchesReceipt_ProviderLocator_ComparesCanonicalIdentity(string reference, bool matches)
    {
        var expected = new PullRequestLocatorDto(
            new("ado", "https://example.visualstudio.com", AdoTestApi.RepositoryId.ToString("B").ToUpperInvariant()),
            "number:00042");
        PullRequestLocatorDto actual = AdoTestApi.Identity with { Reference = reference };

        bool result = Sut.MatchesReceipt(AdoTestApi.Origin, expected, actual);

        await Assert.That(result).IsEqualTo(matches);
        await Assert.That(_api.SettingsReads).IsEqualTo(0);
        await Assert.That(_api.TokenReads).IsEqualTo(0);
        await Assert.That(_api.Connections).IsEmpty();
    }

    /// <summary>
    /// Finds the change tracking id of a file that sits on the second page of iteration changes.
    /// </summary>
    [Test]
    public async Task Post_ResolvesChangeTrackingAcrossIterationPages()
    {
        // Arrange
        _api.Git.ReadChanges = skip => new GitPullRequestIterationChanges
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

        await Sut.PostAsync(
            AdoTestApi.Origin, AdoTestApi.Identity, "Body", new("src/file.cs", 2, 4, "head"), CancellationToken.None);

        // Act
        var actual = (_api.Git.CreatedThreads.Single()).PullRequestThreadContext.ChangeTrackingId;

        // Assert
        await Assert.That(actual).IsEqualTo(81);
        await Assert.That(_api.Git.ChangeRequests.Count).IsEqualTo(2);
        foreach ((int IterationId, int? Top, int? Skip, int? BaseIterationId) request in _api.Git.ChangeRequests)
        {
            await Assert.That(request.IterationId).IsEqualTo(3);
            await Assert.That(request.BaseIterationId).IsEqualTo(0);
        }
        await Assert.That(_api.Git.ChangeRequests[1].Skip).IsEqualTo(1);
    }

    /// <summary>
    /// Refuses a file comment as a stale revision when summary or iteration no longer match the anchored
    /// commit, or no iteration exists. Nothing is posted.
    /// </summary>
    [Test]
    [Arguments("summary")]
    [Arguments("iteration")]
    [Arguments("missing")]
    public async Task Post_RejectsStaleSourceBeforeDispatch(string change)
    {
        // Arrange
        _api.Git.SourceHead = change == "summary" ? "changed" : "head";
        _api.Git.IterationHead = change == "iteration" ? "changed" : "head";
        _api.Git.EmptyIterations = change == "missing";

        // Act
        Func<Task> act = () =>
            Sut.PostAsync(
                AdoTestApi.Origin, AdoTestApi.Identity, "Body", new("src/file.cs", 2, 4, "head"), CancellationToken.None);

        // Assert
        PullRequestAccessException failure = (await Assert.That(act).ThrowsExactly<PullRequestAccessException>())!;

        await Assert.That(failure.Kind).IsEqualTo(PullRequestFailureKind.StaleRevision);
        await Assert.That(_api.Git.CreatedThreads).IsEmpty();
        await Assert.That((_api.Connections.Single()).IsDisposed).IsTrue();
    }

    /// <summary>
    /// Refuses a file comment when the file is missing or deleted in the iteration (validation) or the change
    /// list is malformed (invalid response). Nothing is posted.
    /// </summary>
    [Test]
    [Arguments("missing", PullRequestFailureKind.Validation)]
    [Arguments("deleted", PullRequestFailureKind.Validation)]
    [Arguments("tracking", PullRequestFailureKind.InvalidResponse)]
    [Arguments("duplicate", PullRequestFailureKind.InvalidResponse)]
    [Arguments("continuation", PullRequestFailureKind.InvalidResponse)]
    [Arguments("entries", PullRequestFailureKind.InvalidResponse)]
    [Arguments("entry", PullRequestFailureKind.InvalidResponse)]
    [Arguments("page", PullRequestFailureKind.InvalidResponse)]
    public async Task Post_RejectsUnresolvableOrMalformedChangesBeforeDispatch(string shape, PullRequestFailureKind expected)
    {
        // Arrange
        _api.Git.ReadChanges = skip =>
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

        // Act
        Func<Task> act = () =>
            Sut.PostAsync(
                AdoTestApi.Origin, AdoTestApi.Identity, "Body", new("src/file.cs", 2, 4, "head"), CancellationToken.None);

        // Assert
        PullRequestAccessException failure = (await Assert.That(act).ThrowsExactly<PullRequestAccessException>())!;

        await Assert.That(failure.Kind).IsEqualTo(expected);
        await Assert.That(_api.Git.CreatedThreads).IsEmpty();
    }

    /// <summary>
    /// Refuses an iteration id that is missing, zero or above 32767.
    /// </summary>
    [Test]
    [Arguments(null)]
    [Arguments(0)]
    [Arguments(32768)]
    public async Task Post_RejectsUnrepresentableIterationBeforeDispatch(int? iterationId)
    {
        // Arrange
        _api.Git.IterationId = iterationId;

        // Act
        Func<Task> act = () =>
            Sut.PostAsync(
                AdoTestApi.Origin, AdoTestApi.Identity, "Body", new("src/file.cs", 2, 4, "head"), CancellationToken.None);

        // Assert
        PullRequestAccessException failure = (await Assert.That(act).ThrowsExactly<PullRequestAccessException>())!;

        await Assert.That(failure.Kind).IsEqualTo(PullRequestFailureKind.InvalidResponse);
        await Assert.That(_api.Git.CreatedThreads).IsEmpty();
    }

    /// <summary>
    /// Reports a malformed post receipt as an invalid response, says the write may have completed and sends it
    /// once.
    /// </summary>
    [Test]
    [Arguments("thread")]
    [Arguments("thread-id")]
    [Arguments("deleted-thread")]
    [Arguments("comments")]
    [Arguments("empty")]
    [Arguments("multiple")]
    [Arguments("comment")]
    [Arguments("comment-id")]
    [Arguments("deleted-comment")]
    [Arguments("system-comment")]
    [Arguments("kind")]
    public async Task Post_RejectsMalformedReceiptWithoutReplayingWrite(string shape)
    {
        // Arrange
        _api.Git.ThreadResponse = thread =>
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

        // Act
        Func<Task> act = () =>
            Sut.PostAsync(AdoTestApi.Origin, AdoTestApi.Identity, "Body", null, CancellationToken.None);

        // Assert
        PullRequestAccessException failure = (await Assert.That(act).ThrowsExactly<PullRequestAccessException>())!;

        await Assert.That(failure.Kind).IsEqualTo(PullRequestFailureKind.InvalidResponse);
        await Assert.That(failure.WriteMayHaveCompleted).IsTrue();
        await Assert.That(failure.Message).Contains("may have completed");
        await Assert.That(_api.Git.CreatedThreads).HasSingleItem();
        await Assert.That((_api.Connections.Single()).IsDisposed).IsTrue();
    }

    /// <summary>
    /// Reports a malformed reply receipt as an invalid response, says the write may have completed and sends it
    /// once.
    /// </summary>
    [Test]
    [Arguments("null")]
    [Arguments("id")]
    [Arguments("deleted")]
    [Arguments("system")]
    [Arguments("parent")]
    [Arguments("target")]
    public async Task Reply_RejectsMalformedReceiptWithoutReplayingWrite(string shape)
    {
        // Arrange
        _api.Git.ReplyResponse = comment =>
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

        // Act
        Func<Task> act = () =>
            Sut.ReplyAsync(AdoTestApi.Origin, Target(), "Reply", CancellationToken.None);

        // Assert
        PullRequestAccessException failure = (await Assert.That(act).ThrowsExactly<PullRequestAccessException>())!;

        await Assert.That(failure.Kind).IsEqualTo(PullRequestFailureKind.InvalidResponse);
        await Assert.That(failure.WriteMayHaveCompleted).IsTrue();
        await Assert.That(failure.Message).Contains("may have completed");
        await Assert.That(_api.Git.CreatedComments).HasSingleItem();
    }

    /// <summary>
    /// Reports an edit receipt that names another comment as an invalid response, after a single update.
    /// </summary>
    [Test]
    public async Task Edit_RejectsAnotherCommentInWriteReceipt()
    {
        // Arrange
        _api.Git.EditResponse = comment =>
        {
            comment.Id = 99;
            return comment;
        };

        // Act
        Func<Task> act = () =>
            Sut.EditAsync(AdoTestApi.Origin, Target(), "Edit", CancellationToken.None);

        // Assert
        PullRequestAccessException failure = (await Assert.That(act).ThrowsExactly<PullRequestAccessException>())!;

        await Assert.That(failure.Kind).IsEqualTo(PullRequestFailureKind.InvalidResponse);
        await Assert.That(failure.WriteMayHaveCompleted).IsTrue();
        await Assert.That(failure.Message).Contains("may have completed");
        await Assert.That(_api.Git.UpdatedComments).HasSingleItem();
    }

    /// <summary>
    /// Refuses reply, edit and delete with an identity mismatch when the target sits in another repository,
    /// request or thread, or is missing, deleted, of another kind or system-authored.
    /// </summary>
    [Test]
    [Arguments("reply")]
    [Arguments("edit")]
    [Arguments("delete")]
    public async Task ExistingComments_RejectWrongScopeOrUnavailableTargetBeforeWrite(string operation)
    {
        // Arrange

        // Act
        var entries = new[] { "repository", "pull-request", "thread", "missing", "deleted", "kind", "system" };

        // Assert
        foreach (string mismatch in entries)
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
            PullRequestAccessException failure = (await Assert.That(() =>
                operation switch
                {
                    "reply" => service.ReplyAsync(AdoTestApi.Origin, Target(), "Reply", CancellationToken.None),
                    "edit" => service.EditAsync(AdoTestApi.Origin, Target(), "Edit", CancellationToken.None),
                    _ => service.DeleteAsync(AdoTestApi.Origin, Target(), CancellationToken.None)
                }).ThrowsExactly<PullRequestAccessException>())!;

            await Assert.That(failure.Kind).IsEqualTo(PullRequestFailureKind.IdentityMismatch);
            await Assert.That(api.Git.CreatedComments).IsEmpty();
            await Assert.That(api.Git.UpdatedComments).IsEmpty();
            await Assert.That(api.Git.DeletedComments).IsEmpty();
        }
    }

    /// <summary>
    /// Rejects a malformed comment reference as an argument error, before settings or the token are read.
    /// </summary>
    [Test]
    [Arguments("kind")]
    [Arguments("thread")]
    [Arguments("comment")]
    [Arguments("range")]
    public async Task ExistingComments_RejectInvalidNativeReferencesBeforeSettings(string shape)
    {
        // Arrange
        CommentReferenceDto target = Target() with
        {
            Kind = shape == "kind" ? (CommentKind)99 : CommentKind.General,
            ThreadId = shape == "thread" ? "0" : "10",
            CommentId = shape == "comment" ? "0" : shape == "range" ? "32768" : "7"
        };

        // Act
        Func<Task> act = () =>
            Sut.ReplyAsync(AdoTestApi.Origin, target, "Reply", CancellationToken.None);

        // Assert
        await Assert.That(act).ThrowsExactly<ArgumentException>();
        await Assert.That(_api.SettingsReads).IsEqualTo(0);
        await Assert.That(_api.TokenReads).IsEqualTo(0);
    }

    /// <summary>
    /// Rejects null, empty or blank content for post, reply and edit as an argument error, before settings or
    /// the token are read.
    /// </summary>
    [Test]
    [Arguments(null)]
    [Arguments("")]
    [Arguments(" ")]
    public async Task Comments_RejectInvalidContentBeforeSettings(string? content)
    {
        // Arrange
        IPullRequestCommentService service = Sut;

        // Act
        Func<Task> act = () =>
            service.PostAsync(AdoTestApi.Origin, AdoTestApi.Identity, content!, null, CancellationToken.None);

        // Assert
        await Assert.That(act).Throws<ArgumentException>();
        await Assert.That(() =>
            service.ReplyAsync(AdoTestApi.Origin, Target(), content!, CancellationToken.None)).Throws<ArgumentException>();
        await Assert.That(() =>
            service.EditAsync(AdoTestApi.Origin, Target(), content!, CancellationToken.None)).Throws<ArgumentException>();

        await Assert.That(_api.SettingsReads).IsEqualTo(0);
        await Assert.That(_api.TokenReads).IsEqualTo(0);
    }

    private static CommentReferenceDto Target() => new(AdoTestApi.Identity, CommentKind.General, "7", "10");
}

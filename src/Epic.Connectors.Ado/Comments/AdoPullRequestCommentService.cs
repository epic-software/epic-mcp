using System.Globalization;
using Epic.Connectors.Ado.PullRequests;
using Epic.Connectors.Ado.Transport;
using Epic.Reviews.Contracts.Comments;
using Epic.Reviews.Contracts.PullRequests;
using Microsoft.TeamFoundation.SourceControl.WebApi;

namespace Epic.Connectors.Ado.Comments;

/// <summary>
/// Posts, answers, edits and deletes comments on one Azure DevOps pull request.
/// </summary>
/// <remarks>
/// <para>
/// Every operation runs in two steps. The first reads the pull request and verifies that it is the one that was
/// asked for; reply, edit and delete also verify that the comment belongs to the thread and the thread to the
/// pull request. The second sends the write, at most once, and checks its receipt. Only a failure of the second
/// step can leave a write in doubt.
/// </para>
/// <para>
/// The service holds no mutable state and is safe to use from any thread.
/// </para>
/// </remarks>
internal sealed class AdoPullRequestCommentService : IPullRequestCommentService
{
    private readonly AdoPullRequestAccess _access;

    /// <summary>
    /// Creates the service on the admission of its connector.
    /// </summary>
    /// <param name="access">Admits every operation and runs it on a connection of its own.</param>
    internal AdoPullRequestCommentService(AdoPullRequestAccess access) => _access = access;

    /// <summary>
    /// Checks that both locators identify the same Azure DevOps pull request, including equivalent organization URLs and GUID spellings.
    /// </summary>
    /// <returns>False when either locator is invalid or identifies a different pull request.</returns>
    public bool MatchesReceipt(string origin, PullRequestLocatorDto expected, PullRequestLocatorDto actual)
    {
        try
        {
            return AdoPullRequestIdentity.Parse(expected) == AdoPullRequestIdentity.Parse(actual);
        }
        catch (PullRequestAccessException)
        {
            return false;
        }
    }

    /// <inheritdoc />
    public async Task<CommentReferenceDto> PostAsync(
        string origin,
        PullRequestLocatorDto identity,
        string content,
        CommentAnchorDto? anchor,
        CancellationToken cancellationToken)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(content);
        return await _access.WriteAsync<CommentReferenceDto>(nameof(PostAsync), origin, identity, async scope =>
        {
            AdoPullRequest pullRequest = await scope.ReadPullRequestAsync().ConfigureAwait(false);
            GitPullRequestCommentThreadContext? context = anchor is null
                ? null
                : await new AdoCommentAnchorReader(scope).ReadAsync(pullRequest, anchor).ConfigureAwait(false);
            GitPullRequestCommentThread request = CreateThread(content, anchor, context);

            return async () =>
            {
                GitPullRequestCommentThread created = await scope.Git.CreateThreadAsync(
                    request, scope.Project, scope.Repository, scope.Number,
                    cancellationToken: scope.CancellationToken).ConfigureAwait(false);
                return CreateCommentReference(scope.Identity, anchor is null ? CommentKind.General : CommentKind.File, created);
            };
        }, cancellationToken).ConfigureAwait(false);
    }

    /// <inheritdoc />
    public async Task<CommentReferenceDto> ReplyAsync(
        string origin, CommentReferenceDto target, string content, CancellationToken cancellationToken)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(content);
        var reference = AdoCommentReference.Parse(target);
        return await _access.WriteAsync<CommentReferenceDto>(nameof(ReplyAsync), origin, target.PullRequest, async scope =>
        {
            await VerifyCommentAsync(scope, reference).ConfigureAwait(false);
            var request = new Comment
            {
                Content = content,
                CommentType = CommentType.Text,
                ParentCommentId = reference.CommentId
            };

            return async () =>
            {
                Comment created = await scope.Git.CreateCommentAsync(
                    request, scope.Project, scope.Repository, scope.Number, reference.ThreadId,
                    cancellationToken: scope.CancellationToken).ConfigureAwait(false);
                VerifyReceipt(created);
                if (created.ParentCommentId != reference.CommentId || created.Id == reference.CommentId)
                {
                    throw AdoFailure.UnreadableReceipt();
                }

                return new CommentReferenceDto(
                    scope.Identity.Locator, reference.Kind, created.Id.ToString(CultureInfo.InvariantCulture),
                    reference.ThreadId.ToString(CultureInfo.InvariantCulture));
            };
        }, cancellationToken).ConfigureAwait(false);
    }

    /// <inheritdoc />
    public async Task EditAsync(
        string origin, CommentReferenceDto target, string content, CancellationToken cancellationToken)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(content);
        var reference = AdoCommentReference.Parse(target);
        await _access.WriteAsync(nameof(EditAsync), origin, target.PullRequest, async scope =>
        {
            await VerifyCommentAsync(scope, reference).ConfigureAwait(false);

            return async () =>
            {
                Comment updated = await scope.Git.UpdateCommentAsync(
                    new Comment { Content = content }, scope.Project, scope.Repository, scope.Number,
                    reference.ThreadId, reference.CommentId, cancellationToken: scope.CancellationToken).ConfigureAwait(false);
                VerifyReceipt(updated);
                if (updated.Id != reference.CommentId)
                {
                    throw AdoFailure.UnreadableReceipt();
                }
            };
        }, cancellationToken).ConfigureAwait(false);
    }

    /// <inheritdoc />
    public async Task DeleteAsync(string origin, CommentReferenceDto target, CancellationToken cancellationToken)
    {
        var reference = AdoCommentReference.Parse(target);
        await _access.WriteAsync(nameof(DeleteAsync), origin, target.PullRequest, async scope =>
        {
            await VerifyCommentAsync(scope, reference).ConfigureAwait(false);

            return async () => await scope.Git.DeleteCommentAsync(
                scope.Project, scope.Repository, scope.Number, reference.ThreadId, reference.CommentId,
                cancellationToken: scope.CancellationToken).ConfigureAwait(false);
        }, cancellationToken).ConfigureAwait(false);
    }

    /// <summary>
    /// Verifies, before a write, that the pull request is the one that was asked for and that the comment is a
    /// visible comment of a person in the thread it names.
    /// </summary>
    private static async Task VerifyCommentAsync(AdoPullRequestScope scope, AdoCommentReference reference)
    {
        await scope.ReadPullRequestAsync().ConfigureAwait(false);
        GitPullRequestCommentThread thread = await scope.ReadThreadAsync(reference.ThreadId).ConfigureAwait(false);
        if (thread.Id != reference.ThreadId
            || thread.IsDeleted
            || !thread.Comments.Any(comment =>
                comment is { IsDeleted: false, CommentType: CommentType.Text } && comment.Id == reference.CommentId)
            || KindOf(thread) != reference.Kind)
        {
            throw new PullRequestAccessException(
                "The Azure DevOps comment belongs to another thread or is unavailable.", PullRequestFailureKind.IdentityMismatch);
        }
    }

    private static GitPullRequestCommentThread CreateThread(
        string content, CommentAnchorDto? anchor, GitPullRequestCommentThreadContext? context) =>
        new()
        {
            Status = CommentThreadStatus.Active,
            Comments = [new Comment { Content = content, CommentType = CommentType.Text }],
            PullRequestThreadContext = context,
            ThreadContext = anchor is null ? null : new()
            {
                FilePath = "/" + anchor.Path,
                RightFileStart = new() { Line = anchor.StartLine, Offset = 1 },
                RightFileEnd = new() { Line = anchor.EndLine, Offset = 1 }
            }
        };

    /// <summary>
    /// Checks the receipt of a new thread and returns the reference to its one comment.
    /// </summary>
    private static CommentReferenceDto CreateCommentReference(
        AdoPullRequestIdentity identity, CommentKind kind, GitPullRequestCommentThread thread)
    {
        if (thread is null || thread.Id <= 0 || thread.IsDeleted || thread.Comments?.Count != 1 || KindOf(thread) != kind)
        {
            throw AdoFailure.UnreadableReceipt();
        }

        Comment comment = thread.Comments[0];
        VerifyReceipt(comment);
        return new CommentReferenceDto(
            identity.Locator, kind, comment.Id.ToString(CultureInfo.InvariantCulture),
            thread.Id.ToString(CultureInfo.InvariantCulture));
    }

    /// <summary>
    /// Checks that the receipt of a write is a visible comment of a person.
    /// </summary>
    private static void VerifyReceipt(Comment comment)
    {
        if (comment is null || comment.Id <= 0 || comment.IsDeleted || comment.CommentType != CommentType.Text)
        {
            throw AdoFailure.UnreadableReceipt();
        }
    }

    private static CommentKind KindOf(GitPullRequestCommentThread thread) =>
        thread.ThreadContext is null ? CommentKind.General : CommentKind.File;
}

using System.Globalization;
using Epic.Connectors.Ado.PullRequests;
using Epic.Reviews.Contracts.Comments;
using Epic.Reviews.Contracts.PullRequests;
using Microsoft.TeamFoundation.SourceControl.WebApi;

namespace Epic.Connectors.Ado.Comments;

/// <summary>
/// Translates Reviews comment intent without exposing SDK clients or native ID types.
/// </summary>
public sealed class AdoPullRequestCommentService : IPullRequestCommentService
{
    private readonly AdoPullRequestAccess _access;

    /// <summary>
    /// Keeps provider configuration outside Reviews use cases and defers credentials until a valid request.
    /// </summary>
    public AdoPullRequestCommentService(
        Func<CancellationToken, ValueTask<Uri?>> readConfiguredOrganization,
        Func<string?> readToken)
        : this(new AdoPullRequestAccess(readConfiguredOrganization, readToken))
    {
    }

    /// <summary>
    /// Selects an owned SDK connection after origin, settings and credential admission.
    /// </summary>
    /// <param name="readConfiguredOrganization">Reads the trusted organization for the current operation.</param>
    /// <param name="readToken">Reads credentials only after request and organization validation.</param>
    /// <param name="createConnection">Creates the connection owned and disposed by each admitted operation.</param>
    public AdoPullRequestCommentService(
        Func<CancellationToken, ValueTask<Uri?>> readConfiguredOrganization, Func<string?> readToken,
        Func<Uri, string, IAdoConnection> createConnection)
        : this(new AdoPullRequestAccess(readConfiguredOrganization, readToken,
            (organization, token) => createConnection(organization.Value, token)))
    {
        ArgumentNullException.ThrowIfNull(createConnection);
    }

    /// <summary>
    /// Uses the production preflight and connection lifetime when transport is substituted.
    /// </summary>
    internal AdoPullRequestCommentService(AdoPullRequestAccess access)
    {
        ArgumentNullException.ThrowIfNull(access);
        _access = access;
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
        (PullRequestLocatorDto canonicalIdentity, int pullRequestNumber) =
            AdoPullRequestAccess.ParseIdentity(identity, cancellationToken);
        return await _access.ExecuteAsync(origin, canonicalIdentity, async (connection, address) =>
        {
            GitHttpClient git = await connection.GetClientAsync<GitHttpClient>(cancellationToken).ConfigureAwait(false);
            GitPullRequest pullRequest = await ReadAndValidatePullRequestAsync(
                git, address, pullRequestNumber, canonicalIdentity, cancellationToken).ConfigureAwait(false);
            GitPullRequestCommentThreadContext? context = anchor is null ? null
                : await AdoCommentAnchorReader.ReadAsync(
                    git, address, pullRequestNumber, pullRequest, anchor, cancellationToken).ConfigureAwait(false);
            GitPullRequestCommentThread request = CreateThread(content, anchor, context);
            GitPullRequestCommentThread created = await git.CreateThreadAsync(
                request, address.Project, address.Repository, pullRequestNumber,
                cancellationToken: cancellationToken).ConfigureAwait(false);
            return CreateCommentReference(canonicalIdentity, anchor is null ? CommentKind.General : CommentKind.File, created);
        }, isWrite: true, cancellationToken).ConfigureAwait(false);
    }

    /// <inheritdoc />
    public async Task<CommentReferenceDto> ReplyAsync(
        string origin, CommentReferenceDto target, string content, CancellationToken cancellationToken)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(content);
        (int threadId, short commentId) = ParseCommentReference(target);
        (PullRequestLocatorDto canonicalIdentity, int pullRequestNumber) =
            AdoPullRequestAccess.ParseIdentity(target.PullRequest, cancellationToken);
        return await _access.ExecuteAsync(origin, canonicalIdentity, async (connection, address) =>
        {
            GitHttpClient git = await connection.GetClientAsync<GitHttpClient>(cancellationToken).ConfigureAwait(false);
            await ValidateCommentMembershipAsync(
                git, address, pullRequestNumber, canonicalIdentity, target.Kind, threadId, commentId,
                cancellationToken).ConfigureAwait(false);
            var request = new Comment
            {
                Content = content,
                CommentType = CommentType.Text,
                ParentCommentId = commentId
            };
            Comment created = await git.CreateCommentAsync(
                request, address.Project, address.Repository, pullRequestNumber, threadId,
                cancellationToken: cancellationToken).ConfigureAwait(false);
            ValidateCommentReceipt(created);
            if (created.ParentCommentId != commentId || created.Id == commentId)
            {
                throw AdoPullRequestFailure.InvalidResponse(isWrite: true);
            }

            return new CommentReferenceDto(
                canonicalIdentity, target.Kind, created.Id.ToString(CultureInfo.InvariantCulture),
                threadId.ToString(CultureInfo.InvariantCulture));
        }, isWrite: true, cancellationToken).ConfigureAwait(false);
    }

    /// <inheritdoc />
    public async Task EditAsync(
        string origin, CommentReferenceDto target, string content, CancellationToken cancellationToken)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(content);
        (int threadId, short commentId) = ParseCommentReference(target);
        (PullRequestLocatorDto canonicalIdentity, int pullRequestNumber) =
            AdoPullRequestAccess.ParseIdentity(target.PullRequest, cancellationToken);
        await _access.ExecuteAsync(origin, canonicalIdentity, async (connection, address) =>
        {
            GitHttpClient git = await connection.GetClientAsync<GitHttpClient>(cancellationToken).ConfigureAwait(false);
            await ValidateCommentMembershipAsync(
                git, address, pullRequestNumber, canonicalIdentity, target.Kind, threadId, commentId,
                cancellationToken).ConfigureAwait(false);
            Comment updated = await git.UpdateCommentAsync(
                new Comment { Content = content }, address.Project, address.Repository, pullRequestNumber,
                threadId, commentId, cancellationToken: cancellationToken).ConfigureAwait(false);
            ValidateCommentReceipt(updated);
            if (updated.Id != commentId)
            {
                throw AdoPullRequestFailure.InvalidResponse(isWrite: true);
            }
        }, isWrite: true, cancellationToken).ConfigureAwait(false);
    }

    /// <inheritdoc />
    public async Task DeleteAsync(string origin, CommentReferenceDto target, CancellationToken cancellationToken)
    {
        (int threadId, short commentId) = ParseCommentReference(target);
        (PullRequestLocatorDto canonicalIdentity, int pullRequestNumber) =
            AdoPullRequestAccess.ParseIdentity(target.PullRequest, cancellationToken);
        await _access.ExecuteAsync(origin, canonicalIdentity, async (connection, address) =>
        {
            GitHttpClient git = await connection.GetClientAsync<GitHttpClient>(cancellationToken).ConfigureAwait(false);
            await ValidateCommentMembershipAsync(
                git, address, pullRequestNumber, canonicalIdentity, target.Kind, threadId, commentId,
                cancellationToken).ConfigureAwait(false);
            await git.DeleteCommentAsync(
                address.Project, address.Repository, pullRequestNumber, threadId, commentId,
                cancellationToken: cancellationToken).ConfigureAwait(false);
        }, isWrite: true, cancellationToken).ConfigureAwait(false);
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

    private static CommentReferenceDto CreateCommentReference(
        PullRequestLocatorDto identity, CommentKind kind, GitPullRequestCommentThread thread)
    {
        if (thread is null || thread.Id <= 0 || thread.IsDeleted || thread.Comments?.Count != 1
            || (thread.ThreadContext is null ? CommentKind.General : CommentKind.File) != kind)
        {
            throw AdoPullRequestFailure.InvalidResponse(isWrite: true);
        }

        Comment comment = thread.Comments[0];
        ValidateCommentReceipt(comment);
        return new CommentReferenceDto(
            identity, kind, comment.Id.ToString(CultureInfo.InvariantCulture), thread.Id.ToString(CultureInfo.InvariantCulture));
    }

    private static void ValidateCommentReceipt(Comment comment)
    {
        if (comment is null || comment.Id <= 0 || comment.IsDeleted || comment.CommentType != CommentType.Text)
        {
            throw AdoPullRequestFailure.InvalidResponse(isWrite: true);
        }
    }

    private static async Task<GitPullRequest> ReadAndValidatePullRequestAsync(
        GitHttpClient git,
        AdoRepositoryAddress address,
        int pullRequestNumber,
        PullRequestLocatorDto identity,
        CancellationToken cancellationToken)
    {
        GitPullRequest pullRequest = await git.GetPullRequestAsync(
            address.Project, address.Repository, pullRequestNumber, cancellationToken: cancellationToken).ConfigureAwait(false);
        if (pullRequest?.Repository is null || pullRequest.Repository.Id == Guid.Empty || pullRequest.PullRequestId <= 0)
        {
            throw AdoPullRequestFailure.InvalidResponse();
        }

        if (pullRequest.PullRequestId != pullRequestNumber
            || pullRequest.Repository.Id != Guid.Parse(identity.Repository.NativeRepositoryId))
        {
            throw new PullRequestAccessException(
                "Azure DevOps returned another pull request or repository.", PullRequestFailureKind.IdentityMismatch);
        }

        return pullRequest;
    }

    private static async Task ValidateCommentMembershipAsync(
        GitHttpClient git,
        AdoRepositoryAddress address,
        int pullRequestNumber,
        PullRequestLocatorDto identity,
        CommentKind kind,
        int threadId,
        short commentId,
        CancellationToken cancellationToken)
    {
        await ReadAndValidatePullRequestAsync(
            git, address, pullRequestNumber, identity, cancellationToken).ConfigureAwait(false);
        GitPullRequestCommentThread thread = await git.GetPullRequestThreadAsync(
            address.Project, address.Repository, pullRequestNumber, threadId,
            cancellationToken: cancellationToken).ConfigureAwait(false);
        if (thread?.Comments is null)
        {
            throw AdoPullRequestFailure.InvalidResponse();
        }

        if (thread.Id != threadId || thread.IsDeleted
            || !thread.Comments.Any(comment =>
                comment is { IsDeleted: false, CommentType: CommentType.Text } && comment.Id == commentId)
            || (thread.ThreadContext is null ? CommentKind.General : CommentKind.File) != kind)
        {
            throw new PullRequestAccessException(
                "The Azure DevOps comment belongs to another thread or is unavailable.", PullRequestFailureKind.IdentityMismatch);
        }
    }

    private static (int ThreadId, short CommentId) ParseCommentReference(CommentReferenceDto target)
    {
        ArgumentNullException.ThrowIfNull(target);
        if (!Enum.IsDefined(target.Kind)
            || !int.TryParse(target.ThreadId, NumberStyles.None, CultureInfo.InvariantCulture, out int threadId)
            || threadId <= 0
            || !short.TryParse(target.CommentId, NumberStyles.None, CultureInfo.InvariantCulture, out short commentId)
            || commentId <= 0)
        {
            throw new ArgumentException("Choose a valid Azure DevOps comment reference.", nameof(target));
        }

        return (threadId, commentId);
    }
}

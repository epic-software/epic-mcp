using Epic.Reviews.Contracts.PullRequests;

namespace Epic.Reviews.Contracts.Comments;

/// <summary>
/// Lets Reviews dispatch explicit comment intent without depending on a provider's API.
/// </summary>
/// <remarks>
/// A write is dispatched at most once. When its outcome is unknown, because the answer was lost, the provider
/// failed while handling it or its answer cannot be used, the failure sets
/// <see cref="PullRequestAccessException.WriteMayHaveCompleted"/> and its message says that the write may have
/// completed. A refusal of the write leaves it unset, whatever its kind. An implementation that cannot tell
/// whether a failure came before or after the write sets it.
/// A dispatched write is never recalled. A caller that cancels before dispatch gets its own token back in an
/// <see cref="OperationCanceledException"/>. A caller that cancels after dispatch gets the failure of a write
/// whose outcome is unknown, like the caller whose answer was lost.
/// Input is checked before credentials are read, and a failure never carries the provider's own text in its
/// message.
/// </remarks>
public interface IPullRequestCommentService
{
    /// <summary>
    /// Checks the provider identity in a write acknowledgement without contacting the provider.
    /// </summary>
    bool MatchesReceipt(string origin, PullRequestLocatorDto expected, PullRequestLocatorDto actual) =>
        expected == actual;

    /// <summary>
    /// Keeps general discussion and source annotations behind the same Reviews boundary.
    /// </summary>
    /// <exception cref="ArgumentException"><paramref name="content"/> is empty or white space.</exception>
    /// <exception cref="PullRequestAccessException">
    /// The origin or identity cannot be used, the preflight read resolves to another pull request or repository
    /// (<see cref="PullRequestFailureKind.IdentityMismatch"/>), the anchor names a revision that is no longer the
    /// head (<see cref="PullRequestFailureKind.StaleRevision"/>) or lines the provider cannot anchor
    /// (<see cref="PullRequestFailureKind.UnsupportedOperation"/>), credentials are missing or refused, or the
    /// provider refuses or cannot be reached. A write acknowledgement for another identity is
    /// <see cref="PullRequestFailureKind.InvalidResponse"/> with <see cref="PullRequestAccessException.WriteMayHaveCompleted"/> set.
    /// </exception>
    /// <exception cref="OperationCanceledException">
    /// The caller cancelled before dispatch. The exception carries the caller's token. Cancellation after dispatch
    /// reports a <see cref="PullRequestAccessException"/> whose <see cref="PullRequestAccessException.WriteMayHaveCompleted"/> is set.
    /// </exception>
    Task<CommentReferenceDto> PostAsync(string origin, PullRequestLocatorDto identity, string content,
        CommentAnchorDto? anchor, CancellationToken cancellationToken);

    /// <summary>
    /// Requires a native thread; an unsupported reply must not create a substitute top-level comment.
    /// </summary>
    /// <exception cref="ArgumentException">
    /// <paramref name="content"/> is empty or white space, or <paramref name="target"/> is not a reference the
    /// provider can read.
    /// </exception>
    /// <exception cref="PullRequestAccessException">
    /// The provider has no native reply for this kind of comment
    /// (<see cref="PullRequestFailureKind.UnsupportedOperation"/>), the preflight read locates the comment in another
    /// pull request or thread (<see cref="PullRequestFailureKind.IdentityMismatch"/>), or any failure of <see cref="PostAsync"/>.
    /// </exception>
    /// <exception cref="OperationCanceledException">
    /// The caller cancelled before dispatch. The exception carries the caller's token. Cancellation after dispatch
    /// reports a <see cref="PullRequestAccessException"/> whose <see cref="PullRequestAccessException.WriteMayHaveCompleted"/> is set.
    /// </exception>
    Task<CommentReferenceDto> ReplyAsync(string origin, CommentReferenceDto target, string content, CancellationToken cancellationToken);

    /// <summary>
    /// Preserves repository and PR scope when replacing externally owned content.
    /// </summary>
    /// <exception cref="ArgumentException">
    /// <paramref name="content"/> is empty or white space, or <paramref name="target"/> is not a reference the
    /// provider can read.
    /// </exception>
    /// <exception cref="PullRequestAccessException">
    /// The preflight read locates the comment in another pull request or thread
    /// (<see cref="PullRequestFailureKind.IdentityMismatch"/>), or any failure of <see cref="PostAsync"/>.
    /// </exception>
    /// <exception cref="OperationCanceledException">
    /// The caller cancelled before dispatch. The exception carries the caller's token. Cancellation after dispatch
    /// reports a <see cref="PullRequestAccessException"/> whose <see cref="PullRequestAccessException.WriteMayHaveCompleted"/> is set.
    /// </exception>
    Task EditAsync(string origin, CommentReferenceDto target, string content, CancellationToken cancellationToken);

    /// <summary>
    /// Preserves repository and PR scope when removing externally owned content.
    /// </summary>
    /// <exception cref="ArgumentException"><paramref name="target"/> is not a reference the provider can read.</exception>
    /// <exception cref="PullRequestAccessException">
    /// The comment belongs to another pull request or thread
    /// (<see cref="PullRequestFailureKind.IdentityMismatch"/>), or any failure of <see cref="PostAsync"/>.
    /// </exception>
    /// <exception cref="OperationCanceledException">
    /// The caller cancelled before dispatch. The exception carries the caller's token. Cancellation after dispatch
    /// reports a <see cref="PullRequestAccessException"/> whose <see cref="PullRequestAccessException.WriteMayHaveCompleted"/> is set.
    /// </exception>
    Task DeleteAsync(string origin, CommentReferenceDto target, CancellationToken cancellationToken);
}

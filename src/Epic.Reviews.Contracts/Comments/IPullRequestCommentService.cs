using Epic.Reviews.Contracts.PullRequests;

namespace Epic.Reviews.Contracts.Comments;

/// <summary>
/// Lets Reviews dispatch explicit comment intent without depending on a provider's API.
/// </summary>
public interface IPullRequestCommentService
{
    /// <summary>
    /// Keeps general discussion and source annotations behind the same Reviews boundary.
    /// </summary>
    Task<CommentReferenceDto> PostAsync(string origin, PullRequestLocatorDto identity, string content,
        CommentAnchorDto? anchor, CancellationToken cancellationToken);

    /// <summary>
    /// Requires a native thread; an unsupported reply must not create a substitute top-level comment.
    /// </summary>
    Task<CommentReferenceDto> ReplyAsync(string origin, CommentReferenceDto target, string content, CancellationToken cancellationToken);

    /// <summary>
    /// Preserves repository and PR scope when replacing externally owned content.
    /// </summary>
    Task EditAsync(string origin, CommentReferenceDto target, string content, CancellationToken cancellationToken);

    /// <summary>
    /// Preserves repository and PR scope when removing externally owned content.
    /// </summary>
    Task DeleteAsync(string origin, CommentReferenceDto target, CancellationToken cancellationToken);
}

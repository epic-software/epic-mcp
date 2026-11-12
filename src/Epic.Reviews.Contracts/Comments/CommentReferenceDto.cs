using Epic.Reviews.Contracts.PullRequests;

namespace Epic.Reviews.Contracts.Comments;

/// <summary>
/// Distinguishes application intent independently of native comment ID formats.
/// </summary>
public enum CommentKind
{
    /// <summary>
    /// Identifies discussion without a source location.
    /// </summary>
    General,
    /// <summary>
    /// Identifies discussion attached to source lines.
    /// </summary>
    File
}

/// <summary>
/// Keeps native IDs opaque and scoped; a reference does not grant permission to mutate a comment.
/// </summary>
public sealed record CommentReferenceDto(PullRequestLocatorDto PullRequest, CommentKind Kind, string CommentId, string? ThreadId);

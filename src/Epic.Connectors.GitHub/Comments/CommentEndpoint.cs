using System.Globalization;
using Epic.Connectors.GitHub.Comments.Dtos;
using Epic.Connectors.GitHub.Transport;
using Epic.Reviews.Contracts.Comments;
using Epic.Reviews.Contracts.PullRequests;

namespace Epic.Connectors.GitHub.Comments;

/// <summary>
/// Knows where one kind of comment lives at GitHub: a general comment on the issue of the pull request, a file
/// comment on the pull request itself.
/// </summary>
/// <remarks>
/// Only file comments form threads. A thread is named by its first comment, and only a thread takes replies.
/// The two instances hold no state and are safe to share.
/// </remarks>
internal sealed class CommentEndpoint
{
    private readonly Func<GitHubRepositoryAddress, int, GitHubRoute> _comments;
    private readonly Func<GitHubRepositoryAddress, string, GitHubRoute> _comment;
    private readonly Func<GitHubRepositoryAddress, int, GitHubRoute> _parent;
    private readonly Func<CommentDto, Uri?> _readParent;

    private CommentEndpoint(
        CommentKind kind,
        bool hasThreads,
        Func<GitHubRepositoryAddress, int, GitHubRoute> comments,
        Func<GitHubRepositoryAddress, string, GitHubRoute> comment,
        Func<GitHubRepositoryAddress, int, GitHubRoute> parent,
        Func<CommentDto, Uri?> readParent)
    {
        Kind = kind;
        HasThreads = hasThreads;
        _comments = comments;
        _comment = comment;
        _parent = parent;
        _readParent = readParent;
    }

    /// <summary>
    /// Gets the endpoint of comments without a source location.
    /// </summary>
    internal static CommentEndpoint General { get; } = new(
        CommentKind.General,
        hasThreads: false,
        GitHubRoutes.IssueComments,
        GitHubRoutes.IssueComment,
        GitHubRoutes.Issue,
        static comment => comment.IssueUrl);

    /// <summary>
    /// Gets the endpoint of comments on source lines.
    /// </summary>
    internal static CommentEndpoint File { get; } = new(
        CommentKind.File,
        hasThreads: true,
        GitHubRoutes.ReviewComments,
        GitHubRoutes.ReviewComment,
        GitHubRoutes.PullRequest,
        static comment => comment.PullRequestUrl);

    internal CommentKind Kind { get; }

    internal bool HasThreads { get; }

    /// <summary>
    /// Chooses the endpoint of a reference, and rejects a reference whose ids do not fit its kind.
    /// </summary>
    /// <exception cref="ArgumentException">
    /// The kind is unknown, the comment id is not a positive number, a file comment has no thread id, or a
    /// general comment has one.
    /// </exception>
    internal static CommentEndpoint Resolve(CommentReferenceDto target)
    {
        ArgumentNullException.ThrowIfNull(target);

        CommentEndpoint? endpoint = target.Kind switch
        {
            CommentKind.General => General,
            CommentKind.File => File,
            _ => null
        };

        if (endpoint is null || !IsId(target.CommentId) || !endpoint.FitsThread(target.ThreadId))
        {
            throw new ArgumentException("Choose a valid comment reference.", nameof(target));
        }

        return endpoint;
    }

    /// <summary>
    /// Addresses the comments of one pull request, where a new comment is posted.
    /// </summary>
    internal GitHubRoute GetCommentsRoute(GitHubRepositoryAddress address, int number) => _comments(address, number);

    /// <summary>
    /// Addresses one comment, which GitHub does without naming its pull request.
    /// </summary>
    internal GitHubRoute GetCommentRoute(GitHubRepositoryAddress address, string commentId) => _comment(address, commentId);

    /// <summary>
    /// Tells whether a comment reports the given pull request as the place it belongs to.
    /// </summary>
    internal bool IsOn(CommentDto comment, GitHubRepositoryAddress address, int number) =>
        _readParent(comment) is { IsAbsoluteUri: true } parent
        && string.Equals(parent.AbsoluteUri, GitHubRoutes.Absolute(_parent(address, number)), StringComparison.OrdinalIgnoreCase);

    /// <summary>
    /// Builds the reference of a comment that was just created. A new file comment starts its own thread.
    /// </summary>
    internal CommentReferenceDto CreateReference(PullRequestLocatorDto identity, string commentId) =>
        new(identity, Kind, commentId, HasThreads ? commentId : null);

    private bool FitsThread(string? threadId) => HasThreads ? IsId(threadId) : threadId is null;

    private static bool IsId(string? value) =>
        long.TryParse(value, NumberStyles.None, CultureInfo.InvariantCulture, out long id) && id > 0;
}

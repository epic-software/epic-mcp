namespace Epic.Ado.Connector.PullRequests;

/// <summary>
/// Posts, edits and deletes comments on pull requests.
/// </summary>
public interface ICommentService
{
    /// <summary>
    /// Posts a comment as a new thread, on the pull request or on lines of a file.
    /// </summary>
    /// <param name="project">Project name or id.</param>
    /// <param name="repository">Repository name or id.</param>
    /// <param name="pullRequestNumber">Number of the pull request.</param>
    /// <param name="content">Comment text, markdown.</param>
    /// <param name="anchor">Lines to attach the comment to, null for a comment on the pull request itself.</param>
    /// <param name="cancellationToken">Cancels the request.</param>
    /// <returns>Reference to the posted comment, for a later edit or delete.</returns>
    /// <exception cref="ArgumentOutOfRangeException">StartLine is below 1 or EndLine is below StartLine.</exception>
    Task<CommentReference> PostAsync(string project, string repository, int pullRequestNumber, string content, CommentAnchor? anchor, CancellationToken cancellationToken);

    /// <summary>
    /// Posts a comment into an existing thread.
    /// </summary>
    /// <param name="project">Project name or id.</param>
    /// <param name="repository">Repository name or id.</param>
    /// <param name="pullRequestNumber">Number of the pull request.</param>
    /// <param name="threadId">Thread to reply in.</param>
    /// <param name="content">Comment text, markdown.</param>
    /// <param name="cancellationToken">Cancels the request.</param>
    /// <returns>Reference to the posted comment, for a later edit or delete.</returns>
    Task<CommentReference> ReplyAsync(string project, string repository, int pullRequestNumber, int threadId, string content, CancellationToken cancellationToken);

    /// <summary>
    /// Replaces the text of a comment.
    /// </summary>
    /// <param name="project">Project name or id.</param>
    /// <param name="repository">Repository name or id.</param>
    /// <param name="pullRequestNumber">Number of the pull request.</param>
    /// <param name="comment">Comment to edit.</param>
    /// <param name="content">New comment text, markdown.</param>
    /// <param name="cancellationToken">Cancels the request.</param>
    Task EditAsync(string project, string repository, int pullRequestNumber, CommentReference comment, string content, CancellationToken cancellationToken);

    /// <summary>
    /// Deletes a comment.
    /// </summary>
    /// <param name="project">Project name or id.</param>
    /// <param name="repository">Repository name or id.</param>
    /// <param name="pullRequestNumber">Number of the pull request.</param>
    /// <param name="comment">Comment to delete.</param>
    /// <param name="cancellationToken">Cancels the request.</param>
    Task DeleteAsync(string project, string repository, int pullRequestNumber, CommentReference comment, CancellationToken cancellationToken);
}

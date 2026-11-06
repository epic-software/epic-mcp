using Microsoft.TeamFoundation.SourceControl.WebApi;

namespace Epic.Ado.Connector.PullRequests;

/// <summary>
/// Writes pull request comments through the Azure DevOps Git client.
/// </summary>
public sealed class CommentService(GitHttpClient gitClient) : ICommentService
{
    /// <inheritdoc />
    public async Task<CommentReference> PostAsync(string project, string repository, int pullRequestNumber, string content, CommentAnchor? anchor, CancellationToken cancellationToken)
    {
        var thread = new GitPullRequestCommentThread
        {
            Status = CommentThreadStatus.Active,
            Comments = [new Comment { Content = content, CommentType = CommentType.Text }],
            ThreadContext = anchor is null ? null : ToContext(anchor),
        };
        var created = await gitClient.CreateThreadAsync(thread, project, repository, pullRequestNumber, cancellationToken: cancellationToken);
        return new(created.Id, created.Comments.Single().Id);
    }

    /// <inheritdoc />
    public async Task<CommentReference> ReplyAsync(string project, string repository, int pullRequestNumber, int threadId, string content, CancellationToken cancellationToken)
    {
        var created = await gitClient.CreateCommentAsync(new Comment { Content = content, CommentType = CommentType.Text }, project, repository, pullRequestNumber, threadId, cancellationToken: cancellationToken);
        return new(threadId, created.Id);
    }

    /// <inheritdoc />
    public Task EditAsync(string project, string repository, int pullRequestNumber, CommentReference comment, string content, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(comment);
        return gitClient.UpdateCommentAsync(new Comment { Content = content }, project, repository, pullRequestNumber, comment.ThreadId, comment.CommentId, cancellationToken: cancellationToken);
    }

    /// <inheritdoc />
    public Task DeleteAsync(string project, string repository, int pullRequestNumber, CommentReference comment, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(comment);
        return gitClient.DeleteCommentAsync(project, repository, pullRequestNumber, comment.ThreadId, comment.CommentId, cancellationToken: cancellationToken);
    }

    private static CommentThreadContext ToContext(CommentAnchor anchor)
    {
        ArgumentOutOfRangeException.ThrowIfLessThan(anchor.StartLine, 1);
        ArgumentOutOfRangeException.ThrowIfLessThan(anchor.EndLine, anchor.StartLine);
        return new()
        {
            FilePath = anchor.Path.StartsWith('/') ? anchor.Path : "/" + anchor.Path,
            RightFileStart = new CommentPosition { Line = anchor.StartLine, Offset = 1 },
            RightFileEnd = new CommentPosition { Line = anchor.EndLine, Offset = 1 },
        };
    }
}

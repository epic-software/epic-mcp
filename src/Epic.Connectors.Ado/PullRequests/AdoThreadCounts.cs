using Microsoft.TeamFoundation.SourceControl.WebApi;

namespace Epic.Connectors.Ado.PullRequests;

/// <summary>
/// Separates the number of conversations from the number of comments they contain.
/// </summary>
/// <param name="Active">Conversations that are active or pending.</param>
/// <param name="Resolved">Conversations that are fixed, closed, won't fix or by design.</param>
/// <param name="CommentCount">Visible comments and replies of people, across all conversations.</param>
internal readonly record struct AdoThreadCounts(int Active, int Resolved, int CommentCount)
{
    /// <summary>
    /// Counts the conversations among the threads of a pull request.
    /// </summary>
    /// <param name="threads">The threads as Azure DevOps lists them, without empty entries.</param>
    /// <returns>The counts. A deleted thread and a thread without a comment of a person count as nothing.</returns>
    internal static AdoThreadCounts From(IReadOnlyCollection<GitPullRequestCommentThread> threads)
    {
        GitPullRequestCommentThread[] conversations = threads
            .Where(thread => !thread.IsDeleted && (thread.Comments ?? []).Any(IsConversationComment))
            .ToArray();
        return new AdoThreadCounts(
            conversations.Count(thread => thread.Status is CommentThreadStatus.Active or CommentThreadStatus.Pending),
            conversations.Count(thread => thread.Status
                is CommentThreadStatus.Fixed or CommentThreadStatus.WontFix or CommentThreadStatus.Closed or CommentThreadStatus.ByDesign),
            conversations.Sum(thread => thread.Comments.Count(IsConversationComment)));
    }

    /// <summary>
    /// Tells a visible comment of a person from a deleted comment and from a message of the system.
    /// </summary>
    private static bool IsConversationComment(Comment comment) =>
        !comment.IsDeleted && comment.CommentType != CommentType.System;
}

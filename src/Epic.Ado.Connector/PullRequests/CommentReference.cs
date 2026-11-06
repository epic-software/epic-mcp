namespace Epic.Ado.Connector.PullRequests;

/// <summary>
/// Identifies one comment on a pull request.
/// </summary>
/// <param name="ThreadId">Thread the comment belongs to.</param>
/// <param name="CommentId">Comment within the thread.</param>
public sealed record CommentReference(int ThreadId, int CommentId);

/// <summary>
/// Anchors a comment to lines of a file as it is in the pull request's source branch.
/// </summary>
/// <param name="Path">Repository path of the file, with or without a leading slash.</param>
/// <param name="StartLine">First line, 1-based.</param>
/// <param name="EndLine">Last line, 1-based, equal to StartLine for one line.</param>
public sealed record CommentAnchor(string Path, int StartLine, int EndLine);

using System.Text.Json.Serialization;

namespace Epic.Connectors.GitHub.Comments.Dtos;

// Wire names are snake_case: these records are read and written through GitHubRestJsonContext.
internal sealed record CommentDto(long Id, long? InReplyToId = null, Uri? PullRequestUrl = null, Uri? IssueUrl = null);
internal sealed record CommentBody(string Body);
internal sealed record FileCommentBody(string Body, string CommitId, string Path, int Line, string Side,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] int? StartLine = null,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] string? StartSide = null);

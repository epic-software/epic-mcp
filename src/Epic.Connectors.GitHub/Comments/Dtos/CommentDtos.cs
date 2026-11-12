using System.Text.Json.Serialization;

namespace Epic.Connectors.GitHub.Comments.Dtos;

internal sealed record CommentDto(long Id,
    [property: JsonPropertyName("in_reply_to_id")] long? InReplyToId = null,
    [property: JsonPropertyName("pull_request_url")] Uri? PullRequestUrl = null,
    [property: JsonPropertyName("issue_url")] Uri? IssueUrl = null);
internal sealed record CommentBody(string Body);
internal sealed record FileCommentBody(string Body,
    [property: JsonPropertyName("commit_id")] string CommitId, string Path, int Line, string Side,
    [property: JsonPropertyName("start_line"), JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] int? StartLine = null,
    [property: JsonPropertyName("start_side"), JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] string? StartSide = null);

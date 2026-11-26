using System.Text.Json.Serialization;
using Epic.Connectors.GitHub.Comments.Dtos;
using Epic.Connectors.GitHub.Issues.Dtos;
using Epic.Connectors.GitHub.PullRequests.Dtos;

namespace Epic.Connectors.GitHub;

/// <summary>
/// Reads and writes the REST records, whose names are snake_case on the wire.
/// </summary>
/// <remarks>
/// The naming policy turns <c>HtmlUrl</c> into <c>html_url</c>, so a record needs no name attributes. A record
/// that is not listed here cannot be read: the call site names its type information, and the compiler checks it.
/// </remarks>
[JsonSourceGenerationOptions(PropertyNamingPolicy = JsonKnownNamingPolicy.SnakeCaseLower,
    RespectNullableAnnotations = true, RespectRequiredConstructorParameters = true)]
[JsonSerializable(typeof(PullDto))]
[JsonSerializable(typeof(PullDto[]))]
[JsonSerializable(typeof(CommitDto[]))]
[JsonSerializable(typeof(FileDto[]))]
[JsonSerializable(typeof(ReviewDto[]))]
[JsonSerializable(typeof(BranchRuleDto[]))]
[JsonSerializable(typeof(ComparisonDto))]
[JsonSerializable(typeof(CommentDto))]
[JsonSerializable(typeof(CommentBody))]
[JsonSerializable(typeof(FileCommentBody))]
[JsonSerializable(typeof(IssueRepositoryDto))]
[JsonSerializable(typeof(IssueDto))]
[JsonSerializable(typeof(IssueBody))]
internal sealed partial class GitHubRestJsonContext : JsonSerializerContext;

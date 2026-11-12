using System.Text.Json.Serialization;
using Epic.Connectors.GitHub.Comments.Dtos;
using Epic.Connectors.GitHub.PullRequests.Dtos;
using Epic.Connectors.GitHub.Repositories.Dtos;
using Epic.Connectors.GitHub.Transport;

namespace Epic.Connectors.GitHub;

[JsonSourceGenerationOptions(PropertyNamingPolicy = JsonKnownNamingPolicy.CamelCase,
    RespectNullableAnnotations = true, RespectRequiredConstructorParameters = true)]
[JsonSerializable(typeof(PullDto))]
[JsonSerializable(typeof(PullDto[]))]
[JsonSerializable(typeof(CommitDto[]))]
[JsonSerializable(typeof(FileDto[]))]
[JsonSerializable(typeof(ReviewDto[]))]
[JsonSerializable(typeof(BranchRuleDto[]))]
[JsonSerializable(typeof(ComparisonDto))]
[JsonSerializable(typeof(GraphResponse<ReviewDataDto>))]
[JsonSerializable(typeof(GraphRequest<ReviewVariables>))]
[JsonSerializable(typeof(GraphResponse<RepositoryDataDto>))]
[JsonSerializable(typeof(GraphRequest<RepositoryVariables>))]
[JsonSerializable(typeof(CommentDto))]
[JsonSerializable(typeof(CommentBody))]
[JsonSerializable(typeof(FileCommentBody))]
internal sealed partial class GitHubJsonContext : JsonSerializerContext;

using System.Text.Json.Serialization;
using Epic.Connectors.GitHub.PullRequests.Dtos;
using Epic.Connectors.GitHub.Repositories.Dtos;
using Epic.Connectors.GitHub.Transport.GraphQl;

namespace Epic.Connectors.GitHub;

/// <summary>
/// Reads and writes the GraphQL records, whose names are camelCase on the wire.
/// </summary>
/// <remarks>
/// Each query has one request and one response entry. The call site names both, and the compiler checks them.
/// </remarks>
[JsonSourceGenerationOptions(PropertyNamingPolicy = JsonKnownNamingPolicy.CamelCase,
    RespectNullableAnnotations = true, RespectRequiredConstructorParameters = true)]
[JsonSerializable(typeof(GraphRequest<ReviewVariables>), TypeInfoPropertyName = "ReviewEvidenceRequest")]
[JsonSerializable(typeof(GraphResponse<ReviewDataDto>), TypeInfoPropertyName = "ReviewEvidenceResponse")]
[JsonSerializable(typeof(GraphRequest<RepositoryVariables>), TypeInfoPropertyName = "RepositoriesRequest")]
[JsonSerializable(typeof(GraphResponse<RepositoryDataDto>), TypeInfoPropertyName = "RepositoriesResponse")]
internal sealed partial class GitHubGraphQlJsonContext : JsonSerializerContext;

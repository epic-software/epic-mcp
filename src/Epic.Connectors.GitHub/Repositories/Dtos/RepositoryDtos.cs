using System.Text.Json.Serialization;
using Epic.Connectors.GitHub.Transport.GraphQl;

namespace Epic.Connectors.GitHub.Repositories.Dtos;

// Wire names are camelCase: these records are read and written through GitHubGraphQlJsonContext.
internal sealed record DiscoveredRepositoryDto(
    [property: JsonNumberHandling(JsonNumberHandling.AllowReadingFromString)] long FullDatabaseId,
    string Name, DefaultBranchDto? DefaultBranchRef, Uri Url);
internal sealed record DefaultBranchDto(string Name);
internal sealed record RepositoryOwnerDto(PageDto<DiscoveredRepositoryDto> Repositories);
internal sealed record RepositoryDataDto(RepositoryOwnerDto? RepositoryOwner);
internal sealed record RepositoryVariables(string Owner, string? Cursor);

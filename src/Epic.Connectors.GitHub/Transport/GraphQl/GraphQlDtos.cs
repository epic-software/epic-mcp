namespace Epic.Connectors.GitHub.Transport.GraphQl;

// Wire names are camelCase: these records are read and written through GitHubGraphQlJsonContext.
internal sealed record GraphRequest<T>(string Query, T Variables);
internal sealed record GraphResponse<T>(T? Data, GraphError[]? Errors = null);
internal sealed record GraphError(string? Type = null);
internal sealed record PageInfoDto(bool HasNextPage, string? EndCursor);
internal sealed record PageDto<T>(T[] Nodes, PageInfoDto PageInfo);

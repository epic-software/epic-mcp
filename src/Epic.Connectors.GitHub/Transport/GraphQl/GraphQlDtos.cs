namespace Epic.Connectors.GitHub.Transport.GraphQl;

// Wire names are camelCase: these records are read and written through GitHubGraphQlJsonContext.
internal sealed record GraphRequest<T>(string Query, T Variables);
internal sealed record GraphResponse<T>(T? Data, GraphError[]? Errors = null);
internal sealed record GraphError(string? Type = null);
internal sealed record PageInfoDto(bool HasNextPage, string? EndCursor);
internal sealed record PageDto<T>(T[] Nodes, PageInfoDto PageInfo) where T : class
{
    /// <summary>
    /// Rejects incomplete pages before a consumer treats the missing entries as evidence.
    /// </summary>
    internal T[] ReadNodes() => Nodes is null || Array.Exists(Nodes, static node => node is null)
        ? throw GitHubFailure.InvalidResponse()
        : Nodes;
}

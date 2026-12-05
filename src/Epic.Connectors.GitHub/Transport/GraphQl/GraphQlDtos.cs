using Epic.Reviews.Contracts.PullRequests;

namespace Epic.Connectors.GitHub.Transport.GraphQl;

// Wire names are camelCase: these records are read and written through GitHubGraphQlJsonContext.
internal sealed record GraphRequest<T>(string Query, T Variables);
internal sealed record GraphResponse<T>(T? Data, GraphError[]? Errors = null);
internal sealed record GraphError(string? Type = null);
internal sealed record PageInfoDto(bool HasNextPage, string? EndCursor);
/// <summary>
/// Carries one GitHub connection page and its continuation state.
/// </summary>
/// <param name="Nodes">Entries as returned by the provider. Use <see cref="ReadNodes"/> before consuming them.</param>
/// <param name="PageInfo">Continuation metadata for this connection.</param>
internal sealed record PageDto<T>(T[] Nodes, PageInfoDto PageInfo) where T : class
{
    /// <summary>
    /// Rejects incomplete pages before a consumer treats the missing entries as evidence.
    /// </summary>
    /// <exception cref="PullRequestAccessException">
    /// The provider omitted the entries or returned a null entry (<see cref="PullRequestFailureKind.InvalidResponse"/>).
    /// </exception>
    internal T[] ReadNodes() => Nodes is null || Array.Exists(Nodes, static node => node is null)
        ? throw GitHubFailure.InvalidResponse()
        : Nodes;
}

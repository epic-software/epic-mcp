using System.Text.Json.Serialization.Metadata;
using Epic.Reviews.Contracts.PullRequests;

namespace Epic.Connectors.GitHub.Transport.GraphQl;

/// <summary>
/// Runs GitHub GraphQL queries. Its callers choose the query and the JSON type information.
/// </summary>
/// <remarks>
/// A query only reads, so it may be repeated after a transient failure although it is sent as a POST.
/// </remarks>
internal sealed class GitHubGraphQlClient
{
    private readonly GitHubApiConnection _connection;

    /// <summary>
    /// Shares the authenticated connection of the connector.
    /// </summary>
    internal GitHubGraphQlClient(GitHubApiConnection connection)
    {
        ArgumentNullException.ThrowIfNull(connection);

        _connection = connection;
    }

    /// <summary>
    /// Keeps all GraphQL pages of a service operation on the same budget.
    /// </summary>
    internal Task<T> RunAsync<T>(Func<Task<T>> run, CancellationToken cancellationToken) => _connection.RunAsync(run, cancellationToken);

    /// <summary>
    /// Rejects partial results instead of turning a failed field into empty evidence.
    /// </summary>
    internal async Task<T> QueryAsync<T, TVariables>(
        string query,
        TVariables variables,
        JsonTypeInfo<GraphRequest<TVariables>> requestInfo,
        JsonTypeInfo<GraphResponse<T>> responseInfo,
        CancellationToken cancellationToken)
    {
        var body = new GraphRequest<TVariables>(query, variables);
        var request = new GitHubRequest(HttpMethod.Post, GitHubRoutes.GraphQl, IsWrite: false, () => GitHubJson.Write(body, requestInfo));

        return await _connection.SendAsync(
            request,
            async (response, activity, deadline) =>
            {
                GraphResponse<T> envelope = await GitHubJson.ReadAsync(response, responseInfo, isWrite: false, activity, deadline).ConfigureAwait(false);
                if (envelope.Errors is { Length: > 0 } || envelope.Data is null)
                {
                    throw new PullRequestAccessException(
                        "GitHub could not read complete evidence. Check repository and pull request read permissions.",
                        PullRequestFailureKind.IncompleteDetail);
                }

                return envelope.Data;
            },
            expectedFailure: null,
            cancellationToken).ConfigureAwait(false);
    }
}

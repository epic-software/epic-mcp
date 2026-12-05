using Microsoft.TeamFoundation.SourceControl.WebApi;
using Microsoft.VisualStudio.Services.WebApi;

namespace Epic.Connectors.Ado;

/// <summary>
/// One authenticated connection to an Azure DevOps organization, which a single operation opens, uses and
/// disposes.
/// </summary>
/// <remarks>
/// This is the one seam of the connector: <see cref="AdoConnector.Create"/> accepts a factory for it, so tests
/// can hand out in-memory SDK clients. The connector calls <see cref="GetClientAsync{T}"/> from one operation
/// at a time, possibly more than once and for more than one client type.
/// </remarks>
public interface IAdoConnection : IDisposable
{
    /// <summary>
    /// Resolves one SDK client of the organization. Nothing is sent before a client is used.
    /// </summary>
    /// <typeparam name="T">The SDK client type, such as the Git or the work item tracking client.</typeparam>
    /// <param name="cancellationToken">Cancels the resolution on behalf of the caller.</param>
    /// <returns>The client. The connection owns it; the caller does not dispose it.</returns>
    /// <exception cref="OperationCanceledException">The caller cancelled.</exception>
    Task<T> GetClientAsync<T>(CancellationToken cancellationToken) where T : VssHttpClientBase;

    /// <summary>
    /// Reads one pull request commit page together with the continuation supplied by the provider.
    /// </summary>
    Task<AdoPullRequestCommitPage> ReadCommitPageAsync(string project, string repository, int pullRequest,
        string? continuationToken, CancellationToken cancellationToken);
}

/// <summary>
/// Preserves provider pagination separately from the commit evidence of a single response.
/// </summary>
public sealed record AdoPullRequestCommitPage(IReadOnlyList<GitCommitRef>? Commits, string? ContinuationToken);

using System.Runtime.Loader;
using Microsoft.VisualStudio.Services.WebApi;

namespace Epic.Connectors.Ado.Transport;

/// <summary>
/// Holds an operation lease on a cached SDK connection.
/// </summary>
/// <remarks>
/// The SDK finds its converters by reflection. A module is loaded into its own load context, so every call
/// into the SDK that may reflect runs inside the load context of this assembly.
/// </remarks>
internal sealed class AdoConnection : IAdoConnection, IAdoPullRequestCommitPages
{
    private readonly AdoCommitReader _commits;
    private Action? _release;

    /// <summary>
    /// Pins the SDK connection and gives raw commit reads the same operation deadline.
    /// </summary>
    internal AdoConnection(VssConnection connection, AdoCommitReader commits, Action release)
    {
        SdkConnection = connection;
        _commits = commits;
        _release = release;
    }

    /// <summary>
    /// Identifies the SDK connection pinned by this lease.
    /// </summary>
    internal VssConnection SdkConnection { get; }

    /// <inheritdoc />
    public async Task<T> GetClientAsync<T>(CancellationToken cancellationToken) where T : VssHttpClientBase
    {
        using AssemblyLoadContext.ContextualReflectionScope reflection = EnterOwnLoadContext();
        return await SdkConnection.GetClientAsync<T>(cancellationToken).ConfigureAwait(false);
    }

    /// <inheritdoc />
    Task<AdoPullRequestCommitPage> IAdoPullRequestCommitPages.ReadCommitPageAsync(string project, string repository, int pullRequest,
        string? continuationToken, CancellationToken cancellationToken) =>
        _commits.ReadCommitPageAsync(project, repository, pullRequest, continuationToken, cancellationToken);

    /// <inheritdoc />
    public void Dispose() => Interlocked.Exchange(ref _release, null)?.Invoke();

    private static AssemblyLoadContext.ContextualReflectionScope EnterOwnLoadContext() =>
        AssemblyLoadContext.EnterContextualReflection(typeof(AdoConnection).Assembly);
}

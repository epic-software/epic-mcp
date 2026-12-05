using System.Runtime.Loader;
using Microsoft.VisualStudio.Services.Common;
using Microsoft.VisualStudio.Services.WebApi;

namespace Epic.Connectors.Ado.Transport;

/// <summary>
/// Owns one authenticated SDK connection, from which an operation resolves only the clients it uses.
/// </summary>
/// <remarks>
/// The SDK finds its converters by reflection. A module is loaded into its own load context, so every call
/// into the SDK that may reflect runs inside the load context of this assembly.
/// </remarks>
internal sealed class AdoConnection : IAdoConnection, IAdoPullRequestCommitPages
{
    private readonly VssConnection _connection;
    private readonly AdoCommitTransport _commits;

    /// <summary>
    /// Creates the connection. No request is sent and no client is resolved yet.
    /// </summary>
    /// <param name="organization">The organization that may receive the token.</param>
    /// <param name="personalAccessToken">The token. It must not be empty.</param>
    internal AdoConnection(AdoOrganizationUrl organization, string personalAccessToken)
    {
        ArgumentNullException.ThrowIfNull(organization);
        ArgumentException.ThrowIfNullOrWhiteSpace(personalAccessToken);
        using AssemblyLoadContext.ContextualReflectionScope reflection = EnterOwnLoadContext();
        _commits = new AdoCommitTransport(organization, personalAccessToken);
        _connection = new VssConnection(organization.Value, new VssBasicCredential(string.Empty, personalAccessToken));
    }

    /// <inheritdoc />
    public async Task<T> GetClientAsync<T>(CancellationToken cancellationToken) where T : VssHttpClientBase
    {
        using AssemblyLoadContext.ContextualReflectionScope reflection = EnterOwnLoadContext();
        return await _connection.GetClientAsync<T>(cancellationToken).ConfigureAwait(false);
    }

    /// <inheritdoc />
    Task<AdoPullRequestCommitPage> IAdoPullRequestCommitPages.ReadCommitPageAsync(string project, string repository, int pullRequest,
        string? continuationToken, CancellationToken cancellationToken) =>
        _commits.ReadCommitPageAsync(project, repository, pullRequest, continuationToken, cancellationToken);

    /// <inheritdoc />
    public void Dispose() => _connection.Dispose();

    private static AssemblyLoadContext.ContextualReflectionScope EnterOwnLoadContext() =>
        AssemblyLoadContext.EnterContextualReflection(typeof(AdoConnection).Assembly);
}

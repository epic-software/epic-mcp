using System.Runtime.Loader;
using Microsoft.VisualStudio.Services.Common;
using Microsoft.VisualStudio.Services.WebApi;

namespace Epic.Connectors.Ado;

/// <summary>
/// Owns one authenticated SDK connection so callers can resolve only the clients they use.
/// </summary>
internal sealed class AdoConnection : IAdoConnection
{
    private readonly VssConnection _connection;

    /// <summary>
    /// Creates a connection without resolving service clients.
    /// </summary>
    internal AdoConnection(AdoOrganizationUrl organization, string personalAccessToken)
    {
        ArgumentNullException.ThrowIfNull(organization);
        ArgumentException.ThrowIfNullOrWhiteSpace(personalAccessToken);
        using AssemblyLoadContext.ContextualReflectionScope reflection = AssemblyLoadContext.EnterContextualReflection(typeof(AdoConnection).Assembly);
        _connection = new VssConnection(organization.Value, new VssBasicCredential(string.Empty, personalAccessToken));
    }

    /// <summary>
    /// Resolves SDK converters from the connector's load context during service discovery.
    /// </summary>
    public async Task<T> GetClientAsync<T>(CancellationToken cancellationToken) where T : VssHttpClientBase
    {
        using AssemblyLoadContext.ContextualReflectionScope reflection = AssemblyLoadContext.EnterContextualReflection(typeof(AdoConnection).Assembly);
        return await _connection.GetClientAsync<T>(cancellationToken).ConfigureAwait(false);
    }

    /// <inheritdoc />
    public void Dispose() => _connection.Dispose();
}

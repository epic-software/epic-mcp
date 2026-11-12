using System.Runtime.Loader;
using Microsoft.VisualStudio.Services.Common;
using Microsoft.VisualStudio.Services.WebApi;

namespace Epic.Connectors.Ado;

/// <summary>
/// Owns one authenticated SDK connection so callers can resolve only the clients they use.
/// </summary>
internal sealed class AdoConnection : IDisposable
{
    private readonly VssConnection connection;

    /// <summary>
    /// Creates a connection without resolving service clients.
    /// </summary>
    internal AdoConnection(Uri organization, string personalAccessToken)
    {
        ArgumentNullException.ThrowIfNull(organization);
        ArgumentException.ThrowIfNullOrWhiteSpace(personalAccessToken);
        using var reflection = AssemblyLoadContext.EnterContextualReflection(typeof(AdoConnection).Assembly);
        connection = new VssConnection(organization, new VssBasicCredential(string.Empty, personalAccessToken));
    }

    /// <summary>
    /// Resolves SDK converters from the connector's load context during service discovery.
    /// </summary>
    internal async Task<T> GetClientAsync<T>(CancellationToken cancellationToken) where T : VssHttpClientBase
    {
        using var reflection = AssemblyLoadContext.EnterContextualReflection(typeof(AdoConnection).Assembly);
        return await connection.GetClientAsync<T>(cancellationToken);
    }

    /// <inheritdoc />
    public void Dispose() => connection.Dispose();
}

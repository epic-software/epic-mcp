using Epic.Connectors.Ado;
using Epic.Connectors.Ado.Transport;
using Epic.Workspace.Contracts;

namespace Epic.Testing;

/// <summary>
/// Supplies test credentials without modifying global environment state.
/// </summary>
internal sealed class FixedProviderCredentials(Func<string?> read) : IProviderCredentials
{
    private static readonly AdoTransport s_adoTransport = new(new UnexpectedSend(), TimeProvider.System);

    /// <inheritdoc />
    public ProviderCredential ForHost(string provider) => new(provider, ProviderGrant.Host, read());

    /// <inheritdoc />
    public ProviderCredential ForConnection(WorkspaceProviderConnection connection) =>
        new(connection.Provider, ProviderGrant.Workspace, read());

    /// <inheritdoc />
    public bool IsConfigured(string provider) => ForHost(provider).Secret is not null;

    /// <summary>
    /// Creates an ADO connector whose tests substitute the SDK seam or exercise admission without sending.
    /// </summary>
    internal static AdoConnector CreateAdo(Func<CancellationToken, ValueTask<Uri?>> readConfiguredOrganization,
        Func<string?> readToken, string? missingTokenMessage = null, TimeProvider? clock = null,
        Func<Uri, string, IAdoConnection>? createConnection = null)
    {
        ArgumentNullException.ThrowIfNull(readToken);
        return AdoConnector.Create(readConfiguredOrganization, s_adoTransport, new FixedProviderCredentials(readToken),
            missingTokenMessage, clock, createConnection);
    }

    private sealed class UnexpectedSend : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken) =>
            throw new InvalidOperationException("The test did not provide an SDK or HTTP response.");
    }
}

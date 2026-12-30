using Epic.Connectors.Ado.Rest.Transport;
using Epic.Connectors.GitHub.Transport;
using Epic.Workspace.Contracts;
using Epic.Workspace.Data.Providers;
using Microsoft.Extensions.Logging;

namespace Epic.ContractTests;

/// <summary>
/// Supplies both transport adapters over an in-memory endpoint.
/// </summary>
internal sealed class HostedTestServices : IDisposable
{
    private readonly HttpMessageHandler _handler;
    private readonly GitHubTransport _gitHub;
    private readonly AdoRestTransport _ado;

    internal HostedTestServices(HttpMessageHandler handler, IProviderCredentials credentials, ILogger? logger = null)
    {
        _handler = handler;
        _gitHub = new(handler, TimeProvider.System);
        _ado = new(handler, TimeProvider.System);
        GitHubHttp = new(_gitHub, credentials, TimeProvider.System, logger);
        AdoHttp = new(_ado, credentials, TimeProvider.System, logger);
        Reader = new(() => GitHubHttp, () => AdoHttp);
    }

    internal HostedProviderHttp GitHubHttp { get; }
    internal HostedProviderHttp AdoHttp { get; }
    internal HostedRepositoryReader Reader { get; }

    public void Dispose()
    {
        _ado.Dispose();
        _gitHub.Dispose();
        _handler.Dispose();
    }
}

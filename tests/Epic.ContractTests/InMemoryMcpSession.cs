using System.IO.Pipelines;
using Epic.Mcp;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using ModelContextProtocol.Client;
using ModelContextProtocol.Protocol;

namespace Epic.ContractTests;

/// <summary>
/// Connects a client to one module's MCP registrations over in-memory pipes, so a test sees what a client sees:
/// listed prompts, tool results and the notifications a call sends.
/// </summary>
internal sealed class InMemoryMcpSession : IAsyncDisposable
{
    private readonly IHost _host;

    private InMemoryMcpSession(IHost host, McpClient client)
    {
        _host = host;
        Client = client;
    }

    /// <summary>
    /// The connected client.
    /// </summary>
    internal McpClient Client { get; }

    /// <summary>
    /// The services of the server, as the module and the test registered them.
    /// </summary>
    internal IServiceProvider Services => _host.Services;

    /// <summary>
    /// Starts a server with the module's registrations and connects a client without declared capabilities.
    /// </summary>
    /// <param name="module">The module whose tools and prompts are registered.</param>
    /// <param name="configure">Registers the services the module's tools and prompts take.</param>
    /// <param name="cancellationToken">Cancels the start and the connection.</param>
    /// <returns>The connected session; dispose it to stop the server.</returns>
    internal static async Task<InMemoryMcpSession> StartAsync(IMcpModule module, Action<IServiceCollection> configure,
        CancellationToken cancellationToken)
    {
        var input = new Pipe();
        var output = new Pipe();
        HostApplicationBuilder builder = Host.CreateApplicationBuilder();
        builder.Logging.ClearProviders();
        IMcpServerBuilder mcp = builder.Services.AddMcpServer().WithStreamServerTransport(input.Reader.AsStream(), output.Writer.AsStream())
            .WithToolBoundary();
        configure(builder.Services);
        module.ConfigureMcp(mcp);
        IHost host = builder.Build();
        try
        {
            await host.StartAsync(cancellationToken);
            McpClient client = await McpClient.CreateAsync(new StreamClientTransport(input.Writer.AsStream(), output.Reader.AsStream()),
                cancellationToken: cancellationToken);
            return new(host, client);
        }
        catch
        {
            host.Dispose();
            throw;
        }
    }

    /// <inheritdoc />
    public async ValueTask DisposeAsync()
    {
        await Client.DisposeAsync();
        await _host.StopAsync(CancellationToken.None);
        _host.Dispose();
    }
}

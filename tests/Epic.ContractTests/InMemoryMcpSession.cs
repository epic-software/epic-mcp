using System.IO.Pipelines;
using Epic.Mcp;
using Epic.Testing;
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

    internal IServiceProvider Services => _host.Services;

    /// <summary>
    /// The connected client.
    /// </summary>
    internal McpClient Client { get; }

    /// <summary>
    /// Starts a server with the module's registrations and connects a client without declared capabilities.
    /// </summary>
    /// <param name="module">The module whose tools and prompts are registered.</param>
    /// <param name="configure">Registers the services the module's tools and prompts take.</param>
    /// <param name="cancellationToken">Cancels the start and the connection.</param>
    /// <returns>The connected session; dispose it to stop the server.</returns>
    internal static Task<InMemoryMcpSession> StartAsync(IMcpModule module, Action<IServiceCollection> configure,
        CancellationToken cancellationToken) =>
        StartAsync((services, mcp) =>
        {
            mcp.WithToolBoundary();
            configure(services);
            module.ConfigureMcp(mcp);
        }, cancellationToken);

    /// <summary>
    /// Starts a configured test host and owns it through client handshake and teardown.
    /// </summary>
    internal static async Task<InMemoryMcpSession> StartAsync(
        Action<IServiceCollection, IMcpServerBuilder> configure, CancellationToken cancellationToken,
        ClientCapabilities? capabilities = null, Func<IServiceProvider, CancellationToken, Task>? initialize = null)
    {
        var input = new Pipe();
        var output = new Pipe();
        HostApplicationBuilder builder = Host.CreateApplicationBuilder();
        builder.Logging.ClearProviders();
        IMcpServerBuilder mcp = builder.Services.AddMcpServer().WithStreamServerTransport(input.Reader.AsStream(), output.Writer.AsStream());
        configure(builder.Services, mcp);
        IHost host = builder.Build();
        bool startAttempted = false;
        try
        {
            if (initialize is not null)
            {
                await initialize(host.Services, cancellationToken);
            }

            startAttempted = true;
            await host.StartAsync(cancellationToken);
            using var handshake = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
            handshake.CancelAfter(TimeSpan.FromSeconds(10));
            McpClient client = await McpClient.CreateAsync(new StreamClientTransport(input.Writer.AsStream(), output.Reader.AsStream()),
                new McpClientOptions { Capabilities = capabilities }, cancellationToken: handshake.Token);
            return new(host, client);
        }
        catch (Exception startupFailure)
        {
            try
            {
                await FixtureCleanup.RunAsync(() => StopAsync(host, startAttempted), ((IAsyncDisposable)host).DisposeAsync);
            }
            catch (Exception cleanupFailure)
            {
                throw new AggregateException(startupFailure, cleanupFailure);
            }

            throw;
        }
    }

    /// <inheritdoc />
    public ValueTask DisposeAsync() => FixtureCleanup.RunAsync(
        Client.DisposeAsync, () => StopAsync(_host, started: true), ((IAsyncDisposable)_host).DisposeAsync);

    private static async ValueTask StopAsync(IHost host, bool started)
    {
        if (started)
        {
            using var shutdown = new CancellationTokenSource(TimeSpan.FromSeconds(10));
            await host.StopAsync(shutdown.Token);
        }
    }
}

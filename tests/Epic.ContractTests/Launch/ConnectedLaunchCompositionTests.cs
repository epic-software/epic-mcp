using System.Collections.Concurrent;
using System.IO.Pipelines;
using System.Net;
using System.Text;
using System.Text.Json;
using Epic.Index;
using Epic.Infra.Hosted.Addressing;
using Epic.Infra.Hosted.Http;
using Epic.Mcp;
using Epic.Mcp.Host;
using Epic.Mcp.Hosting;
using Epic.Mcp.Launch;
using Epic.Modules.Workspace;
using Epic.Testing;
using Epic.Workspace.Contracts;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;
using ModelContextProtocol.Client;
using ModelContextProtocol.Protocol;

namespace Epic.ContractTests.Launch;

/// <summary>
/// Verifies the launch of the Index view and the resource of the app in a connected installation as the program composes
/// it from the module catalog: the ticket is asked for only for a caller who may read Index, a refusal of the host
/// costs only the ticket, and the resource declares the host that the launch names, and only when the Index view is
/// enabled.
/// </summary>
[Property("Boundary", "Contract")]
public sealed class ConnectedLaunchCompositionTests : IDisposable
{
    private const string Origin = "https://epic.test";
    private const string Ticket = "view-ticket_0123456789abcdefghij";
    private const string Renewed = "access-token-two";
    private static readonly string[] s_workspaceAndIndex = ["workspace", "index"];
    private readonly TemporaryDirectory _directory = new();

    private string Database => Path.Combine(_directory.Path, "epic.db");

    /// <summary>
    /// Removes the database of the test.
    /// </summary>
    public void Dispose() => _directory.Dispose();

    /// <summary>
    /// A caller who may read Index gets the ticket that the host issued with the origin of the host.
    /// </summary>
    /// <param name="cancellationToken">Cancels the calls when the test run stops.</param>
    [Test]
    [EpicRequirement("REQ-C29")]
    public async Task OpenEpic_CallerWhoMayReadIndex_CarriesTheTicketOfTheHost(CancellationToken cancellationToken)
    {
        // Arrange
        var host = new RoutedHost(HttpStatusCode.OK);
        await using ComposedServer server = await ComposedServer.StartAsync(Database, s_workspaceAndIndex, s_workspaceAndIndex, null, host, cancellationToken);

        // Act
        CallToolResult actual = await server.OpenIndexAsync(cancellationToken);

        // Assert
        await Assert.That((actual.Meta?[AppHostView.MetaKey]?["origin"]?.GetValue<string>(), actual.Meta?[AppHostView.MetaKey]?["ticket"]?.GetValue<string>()))
            .IsEqualTo(((string?)Origin, (string?)Ticket));
    }

    /// <summary>
    /// A caller whom the installation does not allow to read Index gets no ticket, since every Index tool would refuse
    /// it the same data.
    /// </summary>
    /// <param name="cancellationToken">Cancels the calls when the test run stops.</param>
    [Test]
    [EpicRequirement("REQ-C29")]
    public async Task OpenEpic_CallerWhoMayNotReadIndex_CarriesNoTicket(CancellationToken cancellationToken)
    {
        // Arrange
        var host = new RoutedHost(HttpStatusCode.OK);
        await using ComposedServer server = await ComposedServer.StartAsync(Database, s_workspaceAndIndex, s_workspaceAndIndex, WorkspaceActions.Read, host,
            cancellationToken);

        // Act
        CallToolResult actual = await server.OpenIndexAsync(cancellationToken);

        // Assert
        await Assert.That((actual.IsError == true, actual.Meta?[AppHostView.MetaKey]?.ToJsonString())).IsEqualTo((false, (string?)null));
    }

    /// <summary>
    /// For a caller who may not read Index, the host is sent nothing, not even the question what it offers.
    /// </summary>
    /// <param name="cancellationToken">Cancels the calls when the test run stops.</param>
    [Test]
    [EpicRequirement("REQ-C29")]
    public async Task OpenEpic_CallerWhoMayNotReadIndex_SendsTheHostNothing(CancellationToken cancellationToken)
    {
        // Arrange
        var host = new RoutedHost(HttpStatusCode.OK);
        await using ComposedServer server = await ComposedServer.StartAsync(Database, s_workspaceAndIndex, s_workspaceAndIndex, WorkspaceActions.Read, host,
            cancellationToken);

        // Act
        await server.OpenIndexAsync(cancellationToken);

        // Assert
        await Assert.That(host.Requests).IsEmpty();
    }

    /// <summary>
    /// A host that states the operation and refuses the request for a ticket, with 403 or with 401 also after the token
    /// was renewed, costs the ticket and not the launch.
    /// </summary>
    /// <param name="status">The status with which the host refuses.</param>
    /// <param name="cancellationToken">Cancels the calls when the test run stops.</param>
    [Test]
    [EpicRequirement("REQ-C29")]
    [Arguments(HttpStatusCode.Forbidden)]
    [Arguments(HttpStatusCode.Unauthorized)]
    public async Task OpenEpic_HostThatRefusesTheTicket_OpensWithoutIt(HttpStatusCode status, CancellationToken cancellationToken)
    {
        // Arrange
        var host = new RoutedHost(status);
        await using ComposedServer server = await ComposedServer.StartAsync(Database, s_workspaceAndIndex, s_workspaceAndIndex, null, host, cancellationToken);

        // Act
        CallToolResult actual = await server.OpenIndexAsync(cancellationToken);

        // Assert
        await Assert.That((actual.IsError == true, actual.Meta?[AppHostView.MetaKey]?.ToJsonString(), host.TicketRequests))
            .IsEqualTo((false, (string?)null, status == HttpStatusCode.Unauthorized ? 2 : 1));
    }

    /// <summary>
    /// The resource of the app declares as the one address to connect to exactly the origin that the launch hands the
    /// app, so the page may read from the host it is told to read from.
    /// </summary>
    /// <param name="cancellationToken">Cancels the calls when the test run stops.</param>
    [Test]
    [EpicRequirement("REQ-C29")]
    public async Task ReadResource_ConnectedInstallation_DeclaresTheOriginOfTheLaunch(CancellationToken cancellationToken)
    {
        // Arrange
        var host = new RoutedHost(HttpStatusCode.OK);
        await using ComposedServer server = await ComposedServer.StartAsync(Database, s_workspaceAndIndex, s_workspaceAndIndex, null, host, cancellationToken);
        CallToolResult launch = await server.OpenIndexAsync(cancellationToken);
        string? origin = launch.Meta?[AppHostView.MetaKey]?["origin"]?.GetValue<string>();

        // Act
        ReadResourceResult actual = await server.Client.ReadResourceAsync(WorkspaceModule.AppUri, cancellationToken: cancellationToken);

        // Assert
        TextResourceContents contents = await Assert.That(actual.Contents.OfType<TextResourceContents>()).HasSingleItem();
        await Assert.That(contents.Meta?["ui"]?["csp"]?["connectDomains"]?.ToJsonString()).IsEqualTo(JsonSerializer.Serialize(new[] { origin }));
    }

    /// <summary>
    /// A connected installation without the Index view has no page that reads from the host, so it keeps the resource of
    /// a standalone installation: no address to connect to, for any cache and for a week.
    /// </summary>
    /// <param name="cancellationToken">Cancels the calls when the test run stops.</param>
    [Test]
    [EpicRequirement("REQ-C29")]
    public async Task ReadResource_ConnectedInstallationWithoutTheIndexView_IsTheResourceOfAStandaloneOne(CancellationToken cancellationToken)
    {
        // Arrange
        string[] modules = ["workspace", "designer"];
        await using ComposedServer server = await ComposedServer.StartAsync(Database, modules, modules, null, new RoutedHost(HttpStatusCode.OK),
            cancellationToken);

        // Act
        ReadResourceResult actual = await server.Client.ReadResourceAsync(WorkspaceModule.AppUri, cancellationToken: cancellationToken);

        // Assert
        TextResourceContents contents = await Assert.That(actual.Contents.OfType<TextResourceContents>()).HasSingleItem();
        await Assert.That((contents.Meta?["ui"]?["csp"]?["connectDomains"]?.ToJsonString(), actual.CacheScope, actual.TimeToLive))
            .IsEqualTo(((string?)null, (CacheScope?)CacheScope.Public, (TimeSpan?)TimeSpan.FromDays(7)));
    }

    /// <summary>
    /// A connected installation with the Index view declares its host, for the cache of its own user and for an hour.
    /// </summary>
    /// <param name="cancellationToken">Cancels the calls when the test run stops.</param>
    [Test]
    [EpicRequirement("REQ-C29")]
    public async Task ReadResource_ConnectedInstallationWithTheIndexView_DeclaresTheHost(CancellationToken cancellationToken)
    {
        // Arrange
        await using ComposedServer server = await ComposedServer.StartAsync(Database, s_workspaceAndIndex, s_workspaceAndIndex, null,
            new RoutedHost(HttpStatusCode.OK), cancellationToken);

        // Act
        ReadResourceResult actual = await server.Client.ReadResourceAsync(WorkspaceModule.AppUri, cancellationToken: cancellationToken);

        // Assert
        TextResourceContents contents = await Assert.That(actual.Contents.OfType<TextResourceContents>()).HasSingleItem();
        await Assert.That((contents.Meta?["ui"]?["csp"]?["connectDomains"]?.ToJsonString(), actual.CacheScope, actual.TimeToLive))
            .IsEqualTo(("""["https://epic.test"]""", (CacheScope?)CacheScope.Private, (TimeSpan?)TimeSpan.FromHours(1)));
    }

    /// <summary>
    /// For a host with an internationalized name, the resource and the launch both name the host in punycode, the form
    /// a browser gives as its origin and a content security policy accepts, as the same text.
    /// </summary>
    /// <param name="cancellationToken">Cancels the calls when the test run stops.</param>
    [Test]
    [EpicRequirement("REQ-C29")]
    public async Task ReadResource_InternationalizedHostName_DeclaresThePunycodeOriginOfTheLaunch(CancellationToken cancellationToken)
    {
        // Arrange
        await using ComposedServer server = await ComposedServer.StartAsync(Database, s_workspaceAndIndex, s_workspaceAndIndex, null,
            new RoutedHost(HttpStatusCode.OK), cancellationToken, "https://bücher.example");
        CallToolResult launch = await server.OpenIndexAsync(cancellationToken);

        // Act
        ReadResourceResult actual = await server.Client.ReadResourceAsync(WorkspaceModule.AppUri, cancellationToken: cancellationToken);

        // Assert
        TextResourceContents contents = await Assert.That(actual.Contents.OfType<TextResourceContents>()).HasSingleItem();
        await Assert.That((contents.Meta?["ui"]?["csp"]?["connectDomains"]?[0]?.GetValue<string>(), launch.Meta?[AppHostView.MetaKey]?["origin"]?.GetValue<string>()))
            .IsEqualTo(((string?)"https://xn--bcher-kva.example", (string?)"https://xn--bcher-kva.example"));
    }

    /// <summary>
    /// A host given as an IPv6 address has no origin that a content security policy can name, so the launch asks it for
    /// no ticket and opens as before.
    /// </summary>
    /// <param name="cancellationToken">Cancels the calls when the test run stops.</param>
    [Test]
    [EpicRequirement("REQ-C29")]
    public async Task OpenEpic_HostGivenAsAnIpv6Address_AsksForNoTicketAndCarriesNone(CancellationToken cancellationToken)
    {
        // Arrange
        var host = new RoutedHost(HttpStatusCode.OK);
        await using ComposedServer server = await ComposedServer.StartAsync(Database, s_workspaceAndIndex, s_workspaceAndIndex, null, host,
            cancellationToken, "https://[2001:db8::1]");

        // Act
        CallToolResult actual = await server.OpenIndexAsync(cancellationToken);

        // Assert
        await Assert.That((actual.IsError == true, actual.Meta?[AppHostView.MetaKey]?.ToJsonString(), host.TicketRequests))
            .IsEqualTo((false, (string?)null, 0));
    }

    /// <summary>
    /// The origin that the composition hands the Workspace module follows the same rule that the module checks, so an
    /// installation starts for every configured form of a host and declares the origin as a browser writes it: a port
    /// other than 443, a name in mixed case, <c>localhost</c>, a name with a closing dot, which .NET and a browser both
    /// keep, and an IPv4 address, for which it declares none.
    /// </summary>
    /// <param name="address">The configured address of the host.</param>
    /// <param name="expected">The addresses that the resource declares, as JSON, or <see langword="null"/> for none.</param>
    /// <param name="cancellationToken">Cancels the calls when the test run stops.</param>
    [Test]
    [EpicRequirement("REQ-C29")]
    [Arguments("https://epic.test:8443", """["https://epic.test:8443"]""")]
    [Arguments("https://EPIC.Test", """["https://epic.test"]""")]
    [Arguments("https://localhost", """["https://localhost"]""")]
    [Arguments("https://epic.example.", """["https://epic.example."]""")]
    [Arguments("https://192.0.2.1", null)]
    public async Task ReadResource_ConfiguredHost_DeclaresItsBrowserOrigin(string address, string? expected, CancellationToken cancellationToken)
    {
        // Arrange
        await using ComposedServer server = await ComposedServer.StartAsync(Database, s_workspaceAndIndex, s_workspaceAndIndex, null,
            new RoutedHost(HttpStatusCode.OK), cancellationToken, address);

        // Act
        ReadResourceResult actual = await server.Client.ReadResourceAsync(WorkspaceModule.AppUri, cancellationToken: cancellationToken);

        // Assert
        TextResourceContents contents = await Assert.That(actual.Contents.OfType<TextResourceContents>()).HasSingleItem();
        await Assert.That(contents.Meta?["ui"]?["csp"]?["connectDomains"]?.ToJsonString()).IsEqualTo(expected);
    }

    /// <summary>
    /// The resource of an installation whose host is given as an IPv6 address declares no address to connect to.
    /// </summary>
    /// <param name="cancellationToken">Cancels the calls when the test run stops.</param>
    [Test]
    [EpicRequirement("REQ-C29")]
    public async Task ReadResource_HostGivenAsAnIpv6Address_DeclaresNoAddress(CancellationToken cancellationToken)
    {
        // Arrange
        await using ComposedServer server = await ComposedServer.StartAsync(Database, s_workspaceAndIndex, s_workspaceAndIndex, null,
            new RoutedHost(HttpStatusCode.OK), cancellationToken, "https://[2001:db8::1]");

        // Act
        ReadResourceResult actual = await server.Client.ReadResourceAsync(WorkspaceModule.AppUri, cancellationToken: cancellationToken);

        // Assert
        TextResourceContents contents = await Assert.That(actual.Contents.OfType<TextResourceContents>()).HasSingleItem();
        await Assert.That(contents.Meta?["ui"]?["csp"]?["connectDomains"]?.ToJsonString()).IsNull();
    }

    // The program of a connected installation as the module catalog composes it, over two pipes in place of the
    // standard streams and with a host that the test supplies.
    private sealed class ComposedServer(IHost host, HostTransport transport, McpClient client) : IAsyncDisposable
    {
        internal McpClient Client => client;

        internal static async Task<ComposedServer> StartAsync(string database, string[] modules, string[] enabled, string? allowedActions,
            HttpMessageHandler remote, CancellationToken cancellationToken, string? address = null)
        {
            await TestDatabase.CreateAsync(database, cancellationToken);
            HostSettings settings = address is null ? ConnectedIndex.Settings : ConnectedIndex.Settings with
            {
                Address = HostAddress.TryCreate(address, out HostAddress? configured, out _) ? configured : throw new InvalidOperationException()
            };
            IReadOnlyList<string> backend = ModuleSelection.Parse(string.Join(',', modules));
            IReadOnlyList<IMcpModule> composed = ModuleComposition.Create(backend, ModuleCatalog.ForApp(enabled, null, database, settings));
            var transport = new HostTransport(remote, TimeSpan.FromSeconds(30));
            var input = new Pipe();
            var output = new Pipe();
            HostApplicationBuilder builder = Host.CreateApplicationBuilder();
            builder.Logging.ClearProviders();
            var registry = new CapabilityRegistry(composed);
            builder.Services.AddSingleton<ICapabilityAuthorization>(new CapabilityAuthorization(allowedActions));
            builder.Services.AddSingleton(registry);
            builder.Services.AddSingleton<ICapabilityAvailability>(registry);
            ConnectedIndex.Register(builder.Services, transport, new FixedHostTokens(ConnectedIndex.Token, Renewed, keepRenewal: false));
            IMcpServerBuilder mcp = builder.Services.AddEpicServer().WithStreamServerTransport(input.Reader.AsStream(), output.Writer.AsStream());
            ModuleLifecycle.Register(composed, builder.Services, mcp, registry);
            IHost built = builder.Build();
            await ModuleLifecycle.InitializeAsync(composed, built.Services, registry, NullLogger.Instance, cancellationToken);
            await built.StartAsync(cancellationToken);
            // The client displays the app, as the Epic view does.
            ClientCapabilities? capabilities = JsonSerializer.Deserialize<ClientCapabilities>(
                """{"extensions":{"io.modelcontextprotocol/ui":{"mimeTypes":["text/html;profile=mcp-app"]}}}""");
            McpClient client = await McpClient.CreateAsync(new StreamClientTransport(input.Writer.AsStream(), output.Reader.AsStream()),
                new McpClientOptions { Capabilities = capabilities }, cancellationToken: cancellationToken);
            return new(built, transport, client);
        }

        internal Task<CallToolResult> OpenIndexAsync(CancellationToken cancellationToken) =>
            client.CallToolAsync("epic_open", new Dictionary<string, object?> { ["module"] = "index" }, cancellationToken: cancellationToken).AsTask();

        public async ValueTask DisposeAsync()
        {
            await client.DisposeAsync();
            await host.StopAsync();
            host.Dispose();
            transport.Dispose();
        }
    }

    // A host that states every operation, answers the request for a ticket as the test says and finds nothing else.
    private sealed class RoutedHost(HttpStatusCode ticketStatus) : HttpMessageHandler
    {
        private int _ticketRequests;

        internal ConcurrentQueue<string> Requests { get; } = new();

        internal int TicketRequests => Volatile.Read(ref _ticketRequests);

        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            string path = request.RequestUri!.AbsolutePath;
            Requests.Enqueue($"{request.Method} {path}");
            if (path == "/api/index/view-tickets")
            {
                Interlocked.Increment(ref _ticketRequests);
            }

            HttpResponseMessage answer = path switch
            {
                "/api/index/contract" => Json(new { version = IndexContractOperations.Version, operations = IndexContractOperations.All }),
                "/api/index/view-tickets" when ticketStatus == HttpStatusCode.OK => Json(new
                {
                    ticket = Ticket,
                    expiresAt = DateTimeOffset.FromUnixTimeSeconds(DateTimeOffset.UtcNow.AddHours(1).ToUnixTimeSeconds())
                }),
                "/api/index/view-tickets" => new HttpResponseMessage(ticketStatus),
                _ => new HttpResponseMessage(HttpStatusCode.NotFound)
            };
            return Task.FromResult(answer);
        }

        private static HttpResponseMessage Json(object body) =>
            new(HttpStatusCode.OK) { Content = new StringContent(JsonSerializer.Serialize(body), Encoding.UTF8, "application/json") };
    }
}

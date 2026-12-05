using System.IO.Pipelines;
using System.Reflection;
using System.Security.Cryptography;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;
using Epic.Modules.Index;
using Epic.Modules.Workspace;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using ModelContextProtocol;
using ModelContextProtocol.Client;
using ModelContextProtocol.Protocol;
using TUnit.Core.Interfaces;

namespace Epic.ContractTests;

/// <summary>
/// Covers what a host needs to cache the app views and the diagram renderer: a URI that follows the built content,
/// cache hints on the read results, and one renderer for every view.
/// </summary>
[Property("Boundary", "Contract")]
[Property("Requirement", "mcp-app-resources")]
[ClassDataSource<AppResourceHost>(Shared = SharedType.PerClass)]
public sealed class AppResourceTests(AppResourceHost host)
{
    private const string RendererUri = "epic://workspace/mermaid.js";

    private McpClient Sut => host.Client;

    /// <summary>
    /// The version segment of each view URI is the leading part of the SHA-256 hash of the view the module embeds,
    /// so the URI changes exactly when the built view changes.
    /// </summary>
    [Test]
    [Arguments("workspace_app", "workspace", "workspace.html")]
    [Arguments("index_app", "index", "index.html")]
    public async Task ListResources_AppView_NamesTheEmbeddedViewByItsContentHash(string name, string module, string asset)
    {
        // Arrange
        Assembly owner = module == "index" ? typeof(IndexModule).Assembly : typeof(WorkspaceModule).Assembly;
        await using Stream view = owner.GetManifestResourceStream(asset)!;
        string hash = Convert.ToHexStringLower(await SHA256.HashDataAsync(view));

        // Act
        IList<McpClientResource> resources = await Sut.ListResourcesAsync();

        // Assert
        McpClientResource resource = await Assert.That(resources.Where(item => item.Name == name)).HasSingleItem();
        await Assert.That(resource.Uri).IsEqualTo($"ui://epic/{module}/{hash[..16]}/app.html");
    }

    /// <summary>
    /// The Workspace constant that tool attributes point at is the URI the view is listed and read under.
    /// </summary>
    [Test]
    public async Task ReadResource_WorkspaceAppUriConstant_ReturnsTheView(CancellationToken cancellationToken)
    {
        // Arrange
        const string uri = WorkspaceModule.AppUri;

        // Act
        ReadResourceResult result = await Sut.ReadResourceAsync(uri, cancellationToken: cancellationToken);

        // Assert
        await Assert.That(uri).Matches(new Regex(@"^ui://epic/workspace/[0-9a-f]{16}/app\.html$"));
        TextResourceContents contents = await Assert.That(result.Contents.OfType<TextResourceContents>()).HasSingleItem();
        await Assert.That(contents.Uri).IsEqualTo(uri);
        await Assert.That(contents.MimeType).IsEqualTo("text/html;profile=mcp-app");
    }

    /// <summary>
    /// A view read stays fresh for a week because its URI names its content. The renderer keeps one URI across
    /// releases, so it stays fresh for an hour. Neither depends on the user, so any cache may keep them.
    /// </summary>
    [Test]
    [Arguments("workspace_app", 7 * 24)]
    [Arguments("index_app", 7 * 24)]
    [Arguments("workspace_diagram_renderer", 1)]
    public async Task ReadResource_AppAsset_CarriesLifetimeAndPublicScope(string name, int hours, CancellationToken cancellationToken)
    {
        // Arrange
        McpClientResource resource = (await Sut.ListResourcesAsync(cancellationToken: cancellationToken)).Single(item => item.Name == name);

        // Act
        ReadResourceResult result = await Sut.ReadResourceAsync(resource.Uri, cancellationToken: cancellationToken);

        // Assert
        await Assert.That(result.TimeToLive).IsEqualTo(TimeSpan.FromHours(hours));
        await Assert.That(result.CacheScope).IsEqualTo(CacheScope.Public);
        TextResourceContents contents = await Assert.That(result.Contents.OfType<TextResourceContents>()).HasSingleItem();
        await Assert.That(contents.Uri).IsEqualTo(resource.Uri);
        await Assert.That(string.IsNullOrWhiteSpace(contents.Text)).IsFalse();
        // A host reads the hints under the names the 2026-07-28 revision defines, as a whole number of milliseconds.
        JsonObject wire = JsonSerializer.SerializeToNode(result, McpJsonUtilities.DefaultOptions)!.AsObject();
        await Assert.That(wire["ttlMs"]!.GetValue<long>()).IsEqualTo(hours * 3_600_000L);
        await Assert.That(wire["ttlMs"]!.GetValue<long>()).IsLessThanOrEqualTo(int.MaxValue);
        await Assert.That(wire["cacheScope"]!.GetValue<string>()).IsEqualTo("public");
    }

    /// <summary>
    /// Workspace and Index together serve the renderer once, under the Workspace URI both views load.
    /// </summary>
    [Test]
    public async Task ListResources_WorkspaceWithIndex_ServesOneDiagramRenderer(CancellationToken cancellationToken)
    {
        // Arrange

        // Act
        IList<McpClientResource> resources = await Sut.ListResourcesAsync(cancellationToken: cancellationToken);

        // Assert
        McpClientResource renderer = await Assert.That(resources.Where(item => item.MimeType == "text/javascript")).HasSingleItem();
        await Assert.That(renderer.Name).IsEqualTo("workspace_diagram_renderer");
        await Assert.That(renderer.Uri).IsEqualTo(RendererUri);
        await Assert.That(typeof(IndexModule).Assembly.GetManifestResourceNames()).DoesNotContain("mermaid.js");
    }

    /// <summary>
    /// The Index view still gets its renderer when a deployment selects no optional module, because Workspace is
    /// part of every composition and owns the renderer.
    /// </summary>
    [Test]
    public async Task ReadResource_WorkspaceAlone_StillServesTheDiagramRenderer(CancellationToken cancellationToken)
    {
        // Arrange
        await using AppResourceHost workspaceOnly = await AppResourceHost.StartAsync(includeIndex: false);

        // Act
        ReadResourceResult result = await workspaceOnly.Client.ReadResourceAsync(RendererUri, cancellationToken: cancellationToken);

        // Assert
        TextResourceContents contents = await Assert.That(result.Contents.OfType<TextResourceContents>()).HasSingleItem();
        await Assert.That(contents.MimeType).IsEqualTo("text/javascript");
        await Assert.That(contents.Text).Contains("globalThis.mermaid", StringComparison.Ordinal);
    }
}

/// <summary>
/// Serves the production resource registrations of Workspace, and of Index when asked, over paired in-process streams.
/// </summary>
public sealed class AppResourceHost : IAsyncInitializer, IAsyncDisposable
{
    private IHost? _host;

    internal McpClient Client { get; private set; } = null!;

    /// <summary>
    /// Starts the composition that carries both views.
    /// </summary>
    /// <returns>A task that completes when the client is connected.</returns>
    public async Task InitializeAsync() => await ConnectAsync(includeIndex: true);

    /// <summary>
    /// Starts a host for one composition and connects a client to it.
    /// </summary>
    /// <param name="includeIndex">Whether the Index module registers its resources next to Workspace.</param>
    /// <returns>A started host that the caller disposes.</returns>
    internal static async Task<AppResourceHost> StartAsync(bool includeIndex)
    {
        var started = new AppResourceHost();
        await started.ConnectAsync(includeIndex);
        return started;
    }

    private async Task ConnectAsync(bool includeIndex)
    {
        var input = new Pipe();
        var output = new Pipe();
        HostApplicationBuilder builder = Host.CreateApplicationBuilder();
        builder.Logging.ClearProviders();
        IMcpServerBuilder mcp = builder.Services.AddMcpServer().WithStreamServerTransport(input.Reader.AsStream(), output.Writer.AsStream());
        // Reading a resource resolves no module service, so the registrations run without the modules' storage.
        new WorkspaceModule().ConfigureMcp(mcp);
        if (includeIndex)
        {
            new IndexModule().ConfigureMcp(mcp);
        }

        _host = builder.Build();
        await _host.StartAsync();
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(10));
        Client = await McpClient.CreateAsync(new StreamClientTransport(input.Writer.AsStream(), output.Reader.AsStream()),
            cancellationToken: timeout.Token);
    }

    /// <summary>
    /// Closes the client before the host so no request is cut off.
    /// </summary>
    /// <returns>A task that completes when both are released.</returns>
    public async ValueTask DisposeAsync()
    {
        await Client.DisposeAsync();
        if (_host is not null)
        {
            await _host.StopAsync();
            _host.Dispose();
        }
    }
}

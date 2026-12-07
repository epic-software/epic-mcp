using System.Net;
using System.Text.Json;
using System.Text.RegularExpressions;
using Epic.Testing;
using Microsoft.Data.Sqlite;
using ModelContextProtocol.Client;
using ModelContextProtocol.Protocol;

namespace Epic.Process.Tests;

/// <summary>
/// Verifies on the published host what it tells a client about itself and which requests its loopback shell serves.
/// </summary>
[ParallelGroup("Published hosts")]
public sealed class HostProtocolTests
{
    private const string RendererUri = "epic://workspace/mermaid.js";

    private static string Sut => ServerProcess.PublishRoot;

    /// <summary>
    /// Shows the configuration cause on standard error before the MCP host can initialize its logger.
    /// </summary>
    [Test, Property("Requirement", "failure-tracing-startup")]
    public async Task PublishedHost_InvalidWorkspaceScope_ReportsTheCauseOnStandardError()
    {
        const string github = "fixture-secret-github";
        const string ado = "fixture-secret-ado";
        const string ui = "fixture-secret-ui";
        (int exitCode, string error, string output) = await ServerProcess.FailedStartAsync("workspace", Sut, new()
        {
            ["MCP_ALLOWED_WORKSPACES"] = " , ",
            ["EPIC_GITHUB_TOKEN"] = github,
            ["EPIC_ADO_PAT"] = ado,
            ["MCP_UI_TOKEN"] = ui
        });

        await Assert.That(exitCode).IsEqualTo(1);
        await Assert.That(output).IsEmpty();
        await Assert.That(error).Contains("MOD020: Registration failed for 'workspace'.").And
            .Contains("  caused by ArgumentException: MCP_ALLOWED_WORKSPACES must be a comma-separated list of workspace IDs.");
        foreach (string secret in new[] { github, ado, ui })
        {
            await Assert.That(error).DoesNotContain(secret, StringComparison.Ordinal);
        }
    }

    /// <summary>
    /// Verifies that a storage failure classified by a module reaches the scoped tool log with its SQLite cause.
    /// </summary>
    [Test, Property("Requirement", "failure-tracing-tools")]
    [Arguments("DesignerDomains", "designer_domain_list", "DesignerStorageException", "Warning", "Rejected")]
    [Arguments("Indexes", "index_create", "IndexStorageException", "Error", "Unknown")]
    [Arguments("Findings", "reviews_findings_list", "ReviewStorageException", "Warning", "Rejected")]
    public async Task PublishedHost_ClassifiedStorageFailure_LogsTheCause(string table, string tool, string cause,
        string level, string outcome, CancellationToken cancellationToken)
    {
        await using ServerProcess server = await ServerProcess.StartAsync("designer,index,reviews,workspace-catalog", Sut,
            seedCatalog: true, capabilities: ServerProcess.AppsClient);
        var connectionString = new SqliteConnectionStringBuilder { DataSource = Path.ChangeExtension(server.ShutdownPath, ".db") };
        await using (var connection = new SqliteConnection(connectionString.ToString()))
        {
            await connection.OpenAsync(cancellationToken);
            await using SqliteCommand command = connection.CreateCommand();
            command.CommandText = $"ALTER TABLE {table} RENAME TO Unavailable{table}";
            await command.ExecuteNonQueryAsync(cancellationToken);
        }

        Dictionary<string, object?> args = new() { ["workspaceId"] = CatalogSeed.Workspace };
        if (tool == "index_create")
        {
            args["shortKey"] = "fault";
            args["title"] = "Fault";
        }

        CallToolResult result = await server.Client.CallToolAsync(tool, args, cancellationToken: cancellationToken);
        await Assert.That(result.IsError).IsTrue();

        using var deadline = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        deadline.CancelAfter(TimeSpan.FromSeconds(5));
        string[] logs;
        while ((logs = server.Errors.Where(line => line.Contains("\"EventId\":3101", StringComparison.Ordinal)).ToArray()).Length == 0)
        {
            await Task.Delay(TimeSpan.FromMilliseconds(20), deadline.Token);
        }

        string line = await Assert.That(logs).HasSingleItem();
        using var parsed = JsonDocument.Parse(line);
        JsonElement entry = parsed.RootElement;
        await Assert.That(entry.GetProperty("Category").GetString()).IsEqualTo("Epic.Tools");
        await Assert.That(entry.GetProperty("LogLevel").GetString()).IsEqualTo(level);
        await Assert.That(entry.GetProperty("State").GetProperty("Outcome").GetString()).IsEqualTo(outcome);
        await Assert.That(entry.GetProperty("Exception").GetString()!).Contains(cause).And.Contains("SqliteException");
        JsonElement scope = await Assert.That(entry.GetProperty("Scopes").EnumerateArray().Where(item => item.TryGetProperty("Tool", out _)))
            .HasSingleItem();
        await Assert.That(scope.GetProperty("Tool").GetString()).IsEqualTo(tool);
        await Assert.That(scope.GetProperty("RequestId").GetString()).IsNotNull();
    }

    /// <summary>
    /// The published host names itself Epic with a real version, advertises fixed lists and lets a client keep them.
    /// </summary>
    [Test, Property("Requirement", "mcp-server-identity")]
    public async Task PublishedHost_AnyClient_IdentifiesEpicAndServesFixedCacheableLists()
    {
        // Arrange
        await using ServerProcess server = await ServerProcess.StartAsync("workspace", Sut);

        // Act
        Implementation identity = server.Client.ServerInfo!;
        ListToolsResult tools = await server.Client.ListToolsAsync(new ListToolsRequestParams());
        ListResourcesResult resources = await server.Client.ListResourcesAsync(new ListResourcesRequestParams());

        // Assert
        await Assert.That(identity.Name).IsEqualTo("epic");
        await Assert.That(identity.Title).IsEqualTo("Epic");
        await Assert.That(identity.Version).Matches(new Regex(@"^\d+\.\d+\.\d+"));
        await Assert.That(identity.Version).IsNotEqualTo("1.0.0.0");
        await Assert.That(identity.WebsiteUrl).IsEqualTo("https://github.com/epic-software/epic-mcp");
        await Assert.That(server.Client.ServerCapabilities.Tools!.ListChanged).IsFalse();
        await Assert.That(server.Client.ServerCapabilities.Resources!.ListChanged).IsFalse();
        await Assert.That(tools.TimeToLive).IsEqualTo(TimeSpan.FromMinutes(5));
        await Assert.That(tools.CacheScope).IsEqualTo(CacheScope.Private);
        await Assert.That(resources.TimeToLive).IsEqualTo(TimeSpan.FromMinutes(5));
        await Assert.That(resources.CacheScope).IsEqualTo(CacheScope.Private);
        // This client declared no MCP Apps support, so the script of the app view is not offered to it.
        await Assert.That(resources.Resources.Select(resource => resource.Uri)).DoesNotContain(RendererUri);
    }

    /// <summary>
    /// A client that renders the app view is offered the packaged renderer and can read it.
    /// </summary>
    [Test, Property("Requirement", "mcp-app-only-resources")]
    public async Task PublishedHost_ClientWithApps_ListsAndServesTheRenderer()
    {
        // Arrange
        await using ServerProcess server = await ServerProcess.StartAsync("workspace", Sut, capabilities: ServerProcess.AppsClient);

        // Act
        IList<McpClientResource> listed = await server.Client.ListResourcesAsync();
        ReadResourceResult read = await server.Client.ReadResourceAsync(RendererUri);

        // Assert
        await Assert.That(listed.Select(resource => resource.Uri)).Contains(RendererUri);
        TextResourceContents renderer = (await Assert.That(read.Contents.Single()).IsTypeOf<TextResourceContents>())!;
        await Assert.That(renderer.MimeType).IsEqualTo("text/javascript");
        await Assert.That(string.IsNullOrWhiteSpace(renderer.Text)).IsFalse();
    }

    /// <summary>
    /// The loopback shell serves a request that names its own address and refuses one that names another host or origin.
    /// </summary>
    /// <remarks>One host answers every case, because each published host takes seconds to start.</remarks>
    /// <param name="cancellationToken">Cancels the requests when the test run stops.</param>
    [Test, Property("Requirement", "http-shell-origin")]
    public async Task HttpUi_HostAndOriginHeaders_ServeOnlyTheListeningAddress(CancellationToken cancellationToken)
    {
        // Arrange
        await using ServerProcess server = await ServerProcess.StartAsync("workspace", Sut);
        string port = server.Http.BaseAddress!.Port.ToString(System.Globalization.CultureInfo.InvariantCulture);
        (string? Host, string? Origin)[] cases =
        [
            (null, null),
            (null, $"http://127.0.0.1:{port}"),
            ($"attacker.example:{port}", null),
            ($"localhost:{port}", null),
            (null, "http://attacker.example"),
            (null, $"http://localhost:{port}"),
            (null, $"https://127.0.0.1:{port}")
        ];

        // Act
        var actual = new List<HttpStatusCode>();
        foreach ((string? host, string? origin) in cases)
        {
            using var request = new HttpRequestMessage(HttpMethod.Get, "/");
            request.Headers.Host = host;
            if (origin is not null)
            {
                request.Headers.Add("Origin", origin);
            }

            using HttpResponseMessage response = await server.Http.SendAsync(request, cancellationToken);
            actual.Add(response.StatusCode);
        }

        // Assert
        await Assert.That(actual).IsEquivalentTo(new[]
        {
            HttpStatusCode.OK, HttpStatusCode.OK, HttpStatusCode.Forbidden, HttpStatusCode.Forbidden,
            HttpStatusCode.Forbidden, HttpStatusCode.Forbidden, HttpStatusCode.Forbidden
        }, CollectionOrdering.Matching);
    }

    /// <summary>
    /// Tracing is announced on standard error only when the standard OpenTelemetry variables name a collector, and
    /// the host serves the protocol either way, also when the collector does not answer.
    /// </summary>
    /// <param name="endpoint">The OTLP endpoint given to the host, or null when tracing is not configured.</param>
    /// <param name="announced">Whether the host logs that it exports traces.</param>
    [Test, Property("Requirement", "host-telemetry")]
    [Arguments(null, false)]
    [Arguments("http://127.0.0.1:9", true)]
    public async Task PublishedHost_OtlpEndpoint_ExportsTracesOnlyWhenConfigured(string? endpoint, bool announced)
    {
        // Arrange
        await using ServerProcess server = await ServerProcess.StartAsync("workspace", Sut, extra: new()
        {
            ["OTEL_EXPORTER_OTLP_ENDPOINT"] = endpoint,
            ["OTEL_EXPORTER_OTLP_TRACES_ENDPOINT"] = null,
            ["OTEL_TRACES_EXPORTER"] = null,
            ["OTEL_SDK_DISABLED"] = null
        });

        // Act
        IList<McpClientTool> tools = await server.Client.ListToolsAsync();
        CallToolResult opened = await server.Client.CallToolAsync("workspace_open");

        // Assert
        await Assert.That(tools).IsNotEmpty();
        await Assert.That(opened.IsError == true).IsFalse();
        await Assert.That(server.Errors.Any(line => line.Contains("Tracing: exporting over OTLP", StringComparison.Ordinal))).IsEqualTo(announced);
    }
}

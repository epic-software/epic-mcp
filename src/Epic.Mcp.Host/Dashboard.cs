using System.ComponentModel;
using System.Diagnostics;
using System.Globalization;
using System.IO.Pipelines;
using System.Net;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using Epic.Infra.Sqlite;
using Microsoft.AspNetCore.Server.Kestrel.Core;
using ModelContextProtocol;
using ModelContextProtocol.Client;
using ModelContextProtocol.Protocol;

namespace Epic.Mcp.Host;

/// <summary>
/// Hosts the packaged Epic app and its browser bridge on separate loopback origins.
/// </summary>
internal sealed class Dashboard : IAsyncDisposable
{
    private const string LaunchTool = "epic_open";
    private const string AppMimeType = "text/html;profile=mcp-app";
    private const string RendererUri = "epic://workspace/mermaid.js";
    private const string ScriptFile = "dashboard-host.js";

    private readonly Pipe _requests = new();
    private readonly Pipe _responses = new();
    private readonly string _token = Convert.ToHexString(RandomNumberGenerator.GetBytes(32));
    private ListenOptions? _hostListener;
    private ListenOptions? _viewListener;
    private McpClient? _client;
    private string? _view;
    private HashSet<string> _tools = new(StringComparer.Ordinal);

    internal void Listen(KestrelServerOptions options)
    {
        options.Listen(IPAddress.Loopback, 0, listener => _hostListener = listener);
        options.Listen(IPAddress.Loopback, 0, listener => _viewListener = listener);
        options.Limits.MaxRequestBodySize = 15 * 1024 * 1024;
    }

    internal void UseTransport(IMcpServerBuilder server) =>
        server.WithStreamServerTransport(_requests.Reader.AsStream(), _responses.Writer.AsStream());

    internal async Task OpenAsync(CancellationToken cancellationToken)
    {
        var options = new McpClientOptions
        {
            Capabilities = JsonSerializer.Deserialize<ClientCapabilities>(
                """{"extensions":{"io.modelcontextprotocol/ui":{"mimeTypes":["text/html;profile=mcp-app"]}}}""")
        };
        _client = await McpClient.CreateAsync(
            new StreamClientTransport(_requests.Writer.AsStream(), _responses.Reader.AsStream()), options, cancellationToken: cancellationToken);

        IList<McpClientTool> tools = await _client.ListToolsAsync(cancellationToken: cancellationToken);
        string appUri = tools.Single(tool => tool.Name == LaunchTool).ProtocolTool.Meta?["ui"]?["resourceUri"]?.GetValue<string>()
            ?? throw new InvalidOperationException("Epic did not advertise its dashboard.");
        ReadResourceResult app = await _client.ReadResourceAsync(appUri, cancellationToken: cancellationToken);
        _tools = tools.Where(tool => IsAppTool(tool.ProtocolTool, appUri)).Select(tool => tool.Name).ToHashSet(StringComparer.Ordinal);
        _view = app.Contents.OfType<TextResourceContents>().Single(content => content.Uri == appUri && content.MimeType == AppMimeType).Text;

        var url = $"{Origin(_hostListener)}/#key={_token}";
        Console.WriteLine($"Database: {EpicDatabase.ResolvePath()}");
        Console.WriteLine($"Epic dashboard: {url}");
        if (Environment.GetEnvironmentVariable("EPIC_DASHBOARD_NO_BROWSER") == "1")
        {
            return;
        }

        try
        {
            // A browser started in the terminal's process group would receive the dashboard's Ctrl+C.
            ProcessStartInfo opener = new(url) { UseShellExecute = true };
            if (OperatingSystem.IsLinux())
            {
                string[] paths = (Environment.GetEnvironmentVariable("PATH") ?? "").Split(Path.PathSeparator);
                string xdgOpen = paths.Select(path => Path.Combine(path, "xdg-open")).FirstOrDefault(File.Exists)
                    ?? throw new InvalidOperationException("xdg-open is missing.");
                opener = new ProcessStartInfo("/usr/bin/setsid") { ArgumentList = { xdgOpen, url } };
            }

            using var browser = Process.Start(opener);
        }
        catch (Exception error) when (error is Win32Exception or InvalidOperationException)
        {
            Console.Error.WriteLine("Epic could not open a browser. Open the dashboard link from this terminal.");
        }
    }

    internal void Map(WebApplication app)
    {
        app.Use(async (context, next) =>
        {
            HttpRequest request = context.Request;
            int port = context.Connection.LocalPort;
            string origin = request.Headers.Origin.ToString();
            context.Response.Headers.CacheControl = "no-store";
            context.Response.Headers.XContentTypeOptions = "nosniff";
            context.Response.Headers["Referrer-Policy"] = "no-referrer";
            if (!UiRequestOrigin.IsLocal(request.Host, origin, IPAddress.Loopback, port))
            {
                context.Response.StatusCode = StatusCodes.Status403Forbidden;
                return;
            }

            bool onViewOrigin = port == _viewListener?.IPEndPoint?.Port;
            if (onViewOrigin)
            {
                context.Response.Headers.ContentSecurityPolicy = "default-src 'none'; script-src 'unsafe-inline'; style-src 'unsafe-inline'; "
                    + $"font-src data:; img-src data:; connect-src 'none'; frame-ancestors {Origin(_hostListener)}; base-uri 'none'; form-action 'none'";
                if (HttpMethods.IsGet(request.Method) && request.Path == "/view" && _view is { } view)
                {
                    context.Response.ContentType = "text/html; charset=utf-8";
                    await context.Response.WriteAsync(view, Encoding.UTF8, context.RequestAborted);
                }
                else
                {
                    context.Response.StatusCode = StatusCodes.Status404NotFound;
                }
                return;
            }

            context.Response.Headers.ContentSecurityPolicy = $"default-src 'none'; script-src 'self'; style-src 'unsafe-inline'; frame-src {Origin(_viewListener)}; "
                + "connect-src 'self'; frame-ancestors 'none'; base-uri 'none'";
            if (HttpMethods.IsPost(request.Method)
                && (origin.Length == 0 || !request.HasJsonContentType()
                    || !CryptographicOperations.FixedTimeEquals(Encoding.UTF8.GetBytes(request.Headers["X-Epic-Bridge"].ToString()), Encoding.UTF8.GetBytes(_token))))
            {
                context.Response.StatusCode = StatusCodes.Status403Forbidden;
                return;
            }

            await next(context);
        });

        app.MapGet("/", () => Results.Content(Shell(Origin(_viewListener)), "text/html"));
        app.MapGet("/host.js", () => Results.File(Path.Combine(AppContext.BaseDirectory, ScriptFile), "text/javascript"));
        app.MapPost("/launch", (CancellationToken cancellationToken) => CallToolAsync(LaunchTool, null, cancellationToken));
        app.MapPost("/tool", (ToolRequest request, CancellationToken cancellationToken) => request.Name is { } name && _tools.Contains(name)
            ? CallToolAsync(name, request.Arguments, cancellationToken) : Task.FromResult(Results.NotFound()));
        app.MapPost("/resource", async (ResourceRequest request, CancellationToken cancellationToken) =>
        {
            if (request.Uri != RendererUri || _client is not { } client || _view is null)
            {
                return Results.NotFound();
            }
            return Results.Json(await client.ReadResourceAsync(RendererUri, cancellationToken: cancellationToken), McpJsonUtilities.DefaultOptions);
        });
    }

    private async Task<IResult> CallToolAsync(string name, Dictionary<string, JsonElement>? arguments, CancellationToken cancellationToken)
    {
        // This host has installation scope. A view cannot select another host account or thread.
        if (HasHostContext(arguments))
        {
            return Results.BadRequest();
        }
        if (_client is not { } client || _view is null)
        {
            return Results.StatusCode(StatusCodes.Status503ServiceUnavailable);
        }
        var request = new CallToolRequestParams { Name = name, Arguments = arguments };
        return Results.Json(await client.CallToolAsync(request, cancellationToken), McpJsonUtilities.DefaultOptions);
    }

    internal static bool HasHostContext(Dictionary<string, JsonElement>? arguments) =>
        arguments?.Keys.Any(name => string.Equals(name, "context", StringComparison.OrdinalIgnoreCase)) == true;

    internal static bool IsAppTool(Tool tool, string appUri)
    {
        JsonNode? ui = tool.Meta?["ui"];
        var resource = ui?["resourceUri"]?.GetValue<string>();
        return (resource is null || resource == appUri)
            && ui?["visibility"]?.AsArray().Any(visibility => visibility?.GetValue<string>() == "app") == true;
    }

    private static string Origin(ListenOptions? listener) =>
        "http://127.0.0.1:" + (listener?.IPEndPoint?.Port ?? throw new InvalidOperationException("The dashboard is not listening."))
            .ToString(CultureInfo.InvariantCulture);

    private static string Shell(string viewOrigin) => $$"""
        <!doctype html><html lang="en" data-view-url="{{viewOrigin}}/view">
        <meta charset="utf-8"><meta name="viewport" content="width=device-width,initial-scale=1">
        <title>Epic</title>
        <style>body{margin:0}iframe{display:block;width:100%;height:100dvh;border:0}
        #status{position:fixed;inset:1rem auto auto 1rem;background:Canvas;color:CanvasText;padding:.5rem}</style>
        <iframe title="Epic" sandbox="allow-scripts allow-forms allow-same-origin"></iframe>
        <p id="status" role="status">Opening Epic...</p>
        <script type="module" src="/host.js"></script></html>
        """;

    public async ValueTask DisposeAsync()
    {
        if (_client is not null)
        {
            await _client.DisposeAsync();
        }
    }

    private sealed record ToolRequest(string? Name, Dictionary<string, JsonElement>? Arguments);
    private sealed record ResourceRequest(string? Uri);
}

using System.Collections.Concurrent;
using System.Diagnostics;
using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Net.Sockets;
using System.Text.Json;
using ModelContextProtocol.Client;
using ModelContextProtocol.Protocol;

namespace Epic.Architecture.Tests;

internal sealed class ServerProcess : IAsyncDisposable
{
    public static string Repository { get; } = FindRepository();
    public static string PublishRoot => Environment.GetEnvironmentVariable("EPIC_TEST_PUBLISH_ROOT") ?? Path.Combine(Repository, "artifacts", "epic");
    public static string FixtureRoot => Environment.GetEnvironmentVariable("EPIC_TEST_FIXTURE_ROOT") ?? Path.Combine(Repository, "artifacts", "epic-fixtures");
    public static string Dotnet => Environment.GetEnvironmentVariable("EPIC_TEST_DOTNET") ?? Path.Combine(Repository, ".tools", "dotnet", "dotnet.exe");
    public McpClient Client { get; private set; } = null!;
    public HttpClient Http { get; }
    public ConcurrentQueue<string> Errors { get; } = new();
    public string ShutdownPath { get; } = Path.Combine(Repository, "artifacts", "tests", Guid.NewGuid() + ".json");
    private StdioClientTransport? transport;
    private bool stopped;
    private readonly TaskCompletionSource ready = new(TaskCreationOptions.RunContinuationsAsynchronously);
    public int? ExitCode { get; private set; }

    private ServerProcess(int port)
    {
        Http = new() { BaseAddress = new Uri($"http://127.0.0.1:{port}"), Timeout = TimeSpan.FromSeconds(15) };
        Http.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", Token);
    }
    public const string Token = "epic-test-token-with-at-least-32-characters";

    public static async Task<ServerProcess> StartAsync(string? selection, string? moduleRoot = null, Dictionary<string, string?>? extra = null, ClientCapabilities? capabilities = null)
    {
        using var listener = new TcpListener(IPAddress.Loopback, 0);
        listener.Start();
        var port = ((IPEndPoint)listener.LocalEndpoint).Port;
        listener.Stop();
        var server = new ServerProcess(port);
        Directory.CreateDirectory(Path.GetDirectoryName(server.ShutdownPath)!);
        var environment = new Dictionary<string, string?>
        {
            ["MCP_MODULES"] = selection, ["MCP_MODULE_ROOT"] = moduleRoot ?? Path.Combine(PublishRoot, "modules"),
            ["MCP_UI_URL"] = server.Http.BaseAddress!.ToString(), ["MCP_UI_TOKEN"] = Token,
            ["MCP_TEST_DIAGNOSTICS"] = "1", ["MCP_TEST_SHUTDOWN_FILE"] = server.ShutdownPath,
            ["EPIC_DATABASE"] = Path.ChangeExtension(server.ShutdownPath, ".db"),
            ["MCP_FINDINGS_SEED_DEMO"] = null, ["MCP_ALLOWED_ACTIONS"] = null, ["EPIC_FIXTURE"] = null,
            ["DOTNET_ROOT"] = Path.GetDirectoryName(Dotnet)
        };
        if (extra is not null) foreach (var pair in extra) environment[pair.Key] = pair.Value;
        if (environment["EPIC_DATABASE"] is { } database && !File.Exists(database))
            await PrepareDatabaseAsync(database);
        server.transport = new StdioClientTransport(new()
        {
            Command = Dotnet, Arguments = [Path.Combine(PublishRoot, "Epic.Mcp.Host.dll")],
            WorkingDirectory = Repository, EnvironmentVariables = environment,
            StandardErrorLines = server.ObserveLog,
            ShutdownTimeout = TimeSpan.FromSeconds(10)
        });
        try
        {
            using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(20));
            var clientOptions = new McpClientOptions { DiscoverProbeTimeout = Timeout.InfiniteTimeSpan, Capabilities = capabilities };
            server.Client = await McpClient.CreateAsync(server.transport, clientOptions, cancellationToken: timeout.Token);
            await server.ready.Task.WaitAsync(timeout.Token);
            return server;
        }
        catch (Exception error)
        {
            await server.DisposeAsync();
            throw new InvalidOperationException(string.Join(Environment.NewLine, server.Errors), error);
        }
    }

    internal static async Task PrepareDatabaseAsync(string path)
    {
        var start = new ProcessStartInfo(Dotnet)
        {
            RedirectStandardError = true,
            RedirectStandardOutput = true,
            UseShellExecute = false
        };
        start.ArgumentList.Add(Path.Combine(PublishRoot, "tools", "findings-db", "Epic.Findings.Db.dll"));
        start.ArgumentList.Add(path);
        using var process = Process.Start(start)!;
        var error = process.StandardError.ReadToEndAsync();
        var output = process.StandardOutput.ReadToEndAsync();
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(30));
        try { await process.WaitForExitAsync(timeout.Token); }
        catch (OperationCanceledException) { process.Kill(entireProcessTree: true); throw; }
        if (process.ExitCode != 0)
            throw new InvalidOperationException((await error) + (await output));
    }

    public async Task<JsonElement> ProbeAsync() => (await Http.GetFromJsonAsync<JsonElement>("/_test/probe"));
    public async Task<HttpResponseMessage> ActionAsync(string action, object input) =>
        await Http.PostAsJsonAsync("/api/actions/" + action, input);
    public async Task<JsonElement> ActionJsonAsync(string action, object input)
    {
        using var response = await ActionAsync(action, input);
        var body = await response.Content.ReadAsStringAsync();
        if (!response.IsSuccessStatusCode) throw new InvalidOperationException(response.StatusCode + ": " + body);
        return JsonDocument.Parse(body).RootElement.Clone();
    }

    public async Task StopAsync()
    {
        if (stopped) return;
        stopped = true;
        if (Client is not null)
        {
            using var response = await Http.PostAsync("/_test/stop", null);
            response.EnsureSuccessStatusCode();
            try
            {
                // Disposing first can complete the session without stdio process details.
                var completion = await Client.Completion.WaitAsync(TimeSpan.FromSeconds(10));
                ExitCode = ((StdioClientCompletionDetails)completion).ExitCode;
            }
            finally
            {
                await Client.DisposeAsync();
            }
        }
    }
    public async ValueTask DisposeAsync() { await StopAsync(); Http.Dispose(); }

    public static string CopyModules()
    {
        var root = Path.Combine(Repository, "artifacts", "tests", Guid.NewGuid().ToString("N"), "modules");
        foreach (var source in Directory.EnumerateFiles(Path.Combine(PublishRoot, "modules"), "*", SearchOption.AllDirectories))
        {
            var target = Path.Combine(root, Path.GetRelativePath(Path.Combine(PublishRoot, "modules"), source));
            Directory.CreateDirectory(Path.GetDirectoryName(target)!);
            File.Copy(source, target);
        }
        return root;
    }

    public static void ChangeManifest(string root, string id, Action<System.Text.Json.Nodes.JsonObject> change)
    {
        var path = Path.Combine(root, id, "module.json");
        var json = System.Text.Json.Nodes.JsonNode.Parse(File.ReadAllText(path))!.AsObject();
        change(json);
        File.WriteAllText(path, json.ToJsonString(new() { WriteIndented = true }).Replace("\r\n", "\n").Replace("\n", "\r\n") + "\r\n");
    }

    public static async Task<(int ExitCode, string Error, string Output)> FailedStartAsync(string selection, string root, Dictionary<string, string?>? extra = null)
    {
        var start = new ProcessStartInfo(Dotnet) { RedirectStandardInput = true, RedirectStandardOutput = true, RedirectStandardError = true, CreateNoWindow = true };
        start.ArgumentList.Add(Path.Combine(PublishRoot, "Epic.Mcp.Host.dll"));
        start.Environment["MCP_MODULES"] = selection; start.Environment["MCP_MODULE_ROOT"] = root;
        start.Environment.Remove("MCP_UI_URL"); start.Environment.Remove("EPIC_FIXTURE");
        if (extra is not null) foreach (var (key, value) in extra) start.Environment[key] = value;
        using var process = Process.Start(start)!;
        var error = process.StandardError.ReadToEndAsync();
        var output = process.StandardOutput.ReadToEndAsync();
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(20));
        try { await process.WaitForExitAsync(timeout.Token); }
        catch (OperationCanceledException) { process.Kill(entireProcessTree: true); throw; }
        return (process.ExitCode, await error, await output);
    }

    public static async Task<IList<T>> ListOrEmptyAsync<T>(Func<ValueTask<IList<T>>> list)
    {
        try { return await list(); }
        catch (ModelContextProtocol.McpProtocolException error) when ((int)error.ErrorCode == -32601) { return Array.Empty<T>(); }
    }

    private void ObserveLog(string line)
    {
        Errors.Enqueue(line);
        try
        {
            using var document = JsonDocument.Parse(line);
            var root = document.RootElement;
            if (root.TryGetProperty("Category", out var category) && category.GetString() == "Epic.Mcp.Startup" &&
                root.TryGetProperty("State", out var state) && state.TryGetProperty("ModuleCount", out _))
                ready.TrySetResult();
        }
        catch (JsonException) { }
    }

    public async Task<DiscoverySnapshot> DiscoverAsync()
    {
        var tools = await ListOrEmptyAsync(() => Client.ListToolsAsync());
        var resources = await ListOrEmptyAsync(() => Client.ListResourcesAsync());
        var prompts = await ListOrEmptyAsync(() => Client.ListPromptsAsync());
        var probe = await ProbeAsync();
        var declarations = probe.GetProperty("declaredFeatures").EnumerateObject().SelectMany(module => module.Value.EnumerateArray())
            .Select(feature => new Epic.Mcp.McpFeature(feature.GetProperty("kind").GetString()!, feature.GetProperty("name").GetString()!)).ToArray();
        return new(tools.Select(tool => tool.Name).Order(StringComparer.Ordinal).ToArray(),
            resources.Select(resource => resource.Name).Order(StringComparer.Ordinal).ToArray(),
            prompts.Select(prompt => prompt.Name).Order(StringComparer.Ordinal).ToArray(), declarations);
    }
    private static string FindRepository()
    {
        var current = new DirectoryInfo(AppContext.BaseDirectory);
        while (current is not null && !File.Exists(Path.Combine(current.FullName, "Epic.slnx"))) current = current.Parent;
        return current?.FullName ?? throw new InvalidOperationException("Repository not found.");
    }
}

internal sealed record DiscoverySnapshot(string[] Tools, string[] Resources, string[] Prompts, Epic.Mcp.McpFeature[] Declarations);

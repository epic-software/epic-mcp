using System.Collections.Concurrent;
using System.Diagnostics;
using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Net.Sockets;
using System.Runtime.InteropServices;
using System.Text.Json;
using Epic.Database.Migrations;
using Epic.Mcp;
using ModelContextProtocol.Client;
using ModelContextProtocol.Protocol;

namespace Epic.Process.Tests;

internal sealed class ServerProcess : IAsyncDisposable
{
    public static string Repository => Epic.Testing.RepositoryPaths.Root;
    public static string PublishRoot => Path.Combine(PreparedPackages.Root, "epic");
    public static string FixtureRoot => Path.Combine(PreparedPackages.Root, "fixtures");
    public static string Dotnet { get; } = Path.GetFullPath(Path.Combine(RuntimeEnvironment.GetRuntimeDirectory(), "..", "..", "..",
        OperatingSystem.IsWindows() ? "dotnet.exe" : "dotnet"));
    public McpClient Client { get; private set; } = null!;
    public HttpClient Http { get; }
    public ConcurrentQueue<string> Errors { get; } = new();
    public string ShutdownPath { get; } = Path.Combine(PreparedPackages.WorkRoot, Guid.NewGuid() + ".json");
    private StdioClientTransport? _transport;
    private bool _stopped;
    private readonly TaskCompletionSource _ready = new(TaskCreationOptions.RunContinuationsAsynchronously);
    public int? ExitCode { get; private set; }

    private ServerProcess(int port)
    {
        Http = new() { BaseAddress = new Uri($"http://127.0.0.1:{port}"), Timeout = TimeSpan.FromSeconds(15) };
        Http.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", Token);
    }
    public const string Token = "epic-test-token-with-at-least-32-characters";

    public static async Task<ServerProcess> StartAsync(string? selection, string? hostDirectory = null, Dictionary<string, string?>? extra = null, ClientCapabilities? capabilities = null, bool seedCatalog = false)
    {
        using var listener = new TcpListener(IPAddress.Loopback, 0);
        listener.Start();
        var port = ((IPEndPoint)listener.LocalEndpoint).Port;
        listener.Stop();
        var server = new ServerProcess(port);
        Directory.CreateDirectory(Path.GetDirectoryName(server.ShutdownPath)!);
        var environment = new Dictionary<string, string?>
        {
            ["MCP_MODULES"] = selection,
            ["MCP_DEFAULT_MODULE"] = null,
            ["MCP_MODULE_ROOT"] = null,
            ["MCP_UI_URL"] = server.Http.BaseAddress!.ToString(),
            ["MCP_UI_TOKEN"] = Token,
            ["MCP_TEST_DIAGNOSTICS"] = "1",
            ["MCP_TEST_SHUTDOWN_FILE"] = server.ShutdownPath,
            ["EPIC_DATABASE"] = Path.ChangeExtension(server.ShutdownPath, ".db"),
            ["MCP_FINDINGS_SEED_DEMO"] = null,
            ["MCP_ALLOWED_ACTIONS"] = null,
            ["MCP_ALLOWED_WORKSPACES"] = null,
            ["EPIC_FIXTURE"] = null,
            ["DOTNET_ROOT"] = Path.GetDirectoryName(Dotnet)
        };
        if (extra is not null)
        {
            foreach (KeyValuePair<string, string?> pair in extra)
            {
                environment[pair.Key] = pair.Value;
            }
        }

        if (environment["EPIC_DATABASE"] is { } database)
        {
            if (!File.Exists(database))
            {
                await PrepareDatabaseAsync(database);
            }
            // Finding registration admits only catalog repositories; tests that register Findings seed the fixture repository.
            if (seedCatalog)
            {
                await Epic.Testing.CatalogSeed.EnsureRepositoryAsync(database);
            }
        }
        server._transport = new StdioClientTransport(new()
        {
            Command = Dotnet,
            Arguments = [HostAssembly(hostDirectory ?? PublishRoot)],
            WorkingDirectory = Repository,
            EnvironmentVariables = environment,
            StandardErrorLines = server.ObserveLog,
            ShutdownTimeout = TimeSpan.FromSeconds(10)
        });
        using var timeout = new CancellationTokenSource(TimeSpan.FromMinutes(1));
        string phase = "connecting the MCP client";
        try
        {
            var clientOptions = new McpClientOptions { DiscoverProbeTimeout = Timeout.InfiniteTimeSpan, Capabilities = capabilities };
            server.Client = await McpClient.CreateAsync(server._transport, clientOptions, cancellationToken: timeout.Token);
            phase = "waiting for the host startup log";
            await server._ready.Task.WaitAsync(timeout.Token);
            return server;
        }
        catch (Exception error)
        {
            try
            {
                if (server.Client is not null)
                {
                    await server.Client.DisposeAsync();
                }
            }
            finally { server.Http.Dispose(); }

            string logs = string.Join(Environment.NewLine, server.Errors);
            if (error is OperationCanceledException && timeout.IsCancellationRequested)
            {
                throw new TimeoutException($"Published host startup timed out after one minute while {phase}.{Environment.NewLine}{logs}", error);
            }

            throw new InvalidOperationException(logs, error);
        }
    }

    internal static Task PrepareDatabaseAsync(string path) => Epic.Database.Migrations.EpicDatabaseMigrator.ApplyAsync(path).AsTask();

    public async Task<JsonElement> ProbeAsync() => (await Http.GetFromJsonAsync<JsonElement>("/_test/probe"));
    public async Task<HttpResponseMessage> ActionAsync(string action, object input) =>
        await Http.PostAsJsonAsync("/api/actions/" + action, input);
    public async Task<JsonElement> ActionJsonAsync(string action, object input)
    {
        using HttpResponseMessage response = await ActionAsync(action, input);
        var body = await response.Content.ReadAsStringAsync();
        if (!response.IsSuccessStatusCode)
        {
            throw new InvalidOperationException(response.StatusCode + ": " + body);
        }

        return JsonDocument.Parse(body).RootElement.Clone();
    }

    public async Task StopAsync()
    {
        if (_stopped)
        {
            return;
        }

        _stopped = true;
        if (Client is not null)
        {
            using HttpResponseMessage response = await Http.PostAsync("/_test/stop", null);
            response.EnsureSuccessStatusCode();
            try
            {
                // Disposing first can complete the session without stdio process details.
                ClientCompletionDetails completion = await Client.Completion.WaitAsync(TimeSpan.FromSeconds(10));
                ExitCode = ((StdioClientCompletionDetails)completion).ExitCode;
            }
            finally
            {
                await Client.DisposeAsync();
            }
        }
    }
    public async ValueTask DisposeAsync() { await StopAsync(); Http.Dispose(); }

    private static string HostAssembly(string directory) =>
        Path.Combine(directory, directory == FixtureRoot ? "Epic.CompositionHost.dll" : "Epic.Mcp.Host.dll");

    public static async Task<(int ExitCode, string Error, string Output)> FailedStartAsync(string selection, string? root = null, Dictionary<string, string?>? extra = null)
    {
        var start = new ProcessStartInfo(Dotnet) { RedirectStandardInput = true, RedirectStandardOutput = true, RedirectStandardError = true, CreateNoWindow = true };
        start.ArgumentList.Add(HostAssembly(root ?? PublishRoot));
        start.Environment["MCP_MODULES"] = selection; start.Environment.Remove("MCP_MODULE_ROOT");
        start.Environment.Remove("MCP_UI_URL"); start.Environment.Remove("EPIC_FIXTURE");
        if (extra?.ContainsKey("EPIC_DATABASE") != true)
        {
            var database = Path.Combine(PreparedPackages.WorkRoot, Guid.NewGuid() + ".db");
            await PrepareDatabaseAsync(database);
            start.Environment["EPIC_DATABASE"] = database;
        }
        if (extra is not null)
        {
            foreach ((string? key, string? value) in extra)
            {
                start.Environment[key] = value;
            }
        }

        using System.Diagnostics.Process process = System.Diagnostics.Process.Start(start)!;
        Task<string> error = process.StandardError.ReadToEndAsync();
        Task<string> output = process.StandardOutput.ReadToEndAsync();
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(20));
        try { await process.WaitForExitAsync(timeout.Token); }
        catch (OperationCanceledException) { process.Kill(entireProcessTree: true); throw; }
        string stderr = await error;
        string stdout = await output;
        string evidence = Path.Combine(PreparedPackages.WorkRoot, Guid.NewGuid() + ".startup");
        await File.WriteAllTextAsync(evidence + ".stderr.log", stderr.ReplaceLineEndings("\r\n"));
        await File.WriteAllTextAsync(evidence + ".stdout.log", stdout.ReplaceLineEndings("\r\n"));
        return (process.ExitCode, stderr, stdout);
    }

    public static async Task<IList<T>> ListOrEmptyAsync<T>(Func<ValueTask<IList<T>>> list)
    {
        try { return await list(); }
        catch (ModelContextProtocol.McpProtocolException error) when ((int)error.ErrorCode == -32601) { return Array.Empty<T>(); }
    }

    private void ObserveLog(string line)
    {
        Errors.Enqueue(line);
        File.AppendAllText(Path.ChangeExtension(ShutdownPath, ".stderr.log"), line + "\r\n");
        try
        {
            using var document = JsonDocument.Parse(line);
            JsonElement root = document.RootElement;
            if (root.TryGetProperty("Category", out JsonElement category) && category.GetString() == "Epic.Mcp.Startup" &&
                root.TryGetProperty("State", out JsonElement state) && state.TryGetProperty("ModuleCount", out _))
            {
                _ready.TrySetResult();
            }
        }
        catch (JsonException) { }
    }

    public async Task<DiscoverySnapshot> DiscoverAsync()
    {
        IList<McpClientTool> tools = await ListOrEmptyAsync(() => Client.ListToolsAsync());
        IList<McpClientResource> resources = await ListOrEmptyAsync(() => Client.ListResourcesAsync());
        IList<McpClientPrompt> prompts = await ListOrEmptyAsync(() => Client.ListPromptsAsync());
        JsonElement probe = await ProbeAsync();
        McpFeature[] declarations = probe.GetProperty("declaredFeatures").EnumerateObject().SelectMany(module => module.Value.EnumerateArray())
            .Select(feature => new Epic.Mcp.McpFeature(feature.GetProperty("kind").GetString()!, feature.GetProperty("name").GetString()!)).ToArray();
        return new(tools.Select(tool => tool.Name).Order(StringComparer.Ordinal).ToArray(),
            resources.Select(resource => resource.Name).Order(StringComparer.Ordinal).ToArray(),
            prompts.Select(prompt => prompt.Name).Order(StringComparer.Ordinal).ToArray(), declarations);
    }
}

internal sealed record DiscoverySnapshot(string[] Tools, string[] Resources, string[] Prompts, Epic.Mcp.McpFeature[] Declarations);

using System.Collections.Concurrent;
using System.Diagnostics;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Runtime.InteropServices;
using System.Text.Json;
using Epic.Mcp;
using Epic.Testing;
using ModelContextProtocol.Client;
using ModelContextProtocol.Protocol;

namespace Epic.Process.Tests;

internal sealed class ServerProcess : IAsyncDisposable
{
    public static string Repository => Epic.Testing.RepositoryPaths.Root;
    public static string PublishRoot => Path.Combine(PreparedPackages.Root, "epic");
    public static string FixtureRoot => Path.Combine(PreparedPackages.Root, "fixtures");

    /// <summary>
    /// Declares the MCP Apps extension, as a client that renders the Epic app view does.
    /// </summary>
    /// <remarks>The host lists and runs tools declared for the app view alone only for such a client.</remarks>
    public static ClientCapabilities AppsClient { get; } = JsonSerializer.Deserialize<ClientCapabilities>(
        """{"extensions":{"io.modelcontextprotocol/ui":{"mimeTypes":["text/html;profile=mcp-app"]}}}""")!;
    public static string Dotnet { get; } = Path.GetFullPath(Path.Combine(RuntimeEnvironment.GetRuntimeDirectory(), "..", "..", "..",
        OperatingSystem.IsWindows() ? "dotnet.exe" : "dotnet"));
    public McpClient Client { get; private set; } = null!;
    public HttpClient Http { get; }
    public ConcurrentQueue<string> Errors { get; } = new();
    public string ShutdownPath { get; } = Path.Combine(PreparedPackages.WorkRoot, Guid.NewGuid() + ".json");
    private bool _stopped;
    private readonly TaskCompletionSource _ready = new(TaskCreationOptions.RunContinuationsAsynchronously);
    public int? ExitCode { get; private set; }

    private ServerProcess()
    {
        Http = new() { Timeout = TimeSpan.FromSeconds(15) };
        Http.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", Token);
    }
    public const string Token = "epic-test-token-with-at-least-32-characters";

    public static async Task<ServerProcess> StartAsync(string? selection, string? hostDirectory = null, Dictionary<string, string?>? extra = null,
        ClientCapabilities? capabilities = null, bool seedCatalog = false, CancellationToken cancellationToken = default)
    {
        var server = new ServerProcess();
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        string phase = "preparing the database";
        try
        {
            Directory.CreateDirectory(Path.GetDirectoryName(server.ShutdownPath)!);
            var environment = new Dictionary<string, string?>
            {
                ["MCP_MODULES"] = selection,
                ["MCP_DEFAULT_MODULE"] = null,
                ["MCP_MODULE_ROOT"] = null,
                ["MCP_UI_URL"] = "http://127.0.0.1:0",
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
                    await TestDatabase.CreateAsync(database, cancellationToken);
                }
                // Finding registration admits only catalog repositories; tests that register Findings seed the fixture repository.
                if (seedCatalog)
                {
                    await CatalogSeed.EnsureRepositoryAsync(database, cancellationToken: cancellationToken);
                }
            }

            phase = "connecting the MCP client";
            var transport = new StdioClientTransport(new()
            {
                Command = Dotnet,
                Arguments = [HostAssembly(hostDirectory ?? PublishRoot)],
                WorkingDirectory = Repository,
                EnvironmentVariables = environment,
                StandardErrorLines = server.ObserveLog,
                ShutdownTimeout = TimeSpan.FromSeconds(10)
            });
            timeout.CancelAfter(TimeSpan.FromMinutes(1));
            var clientOptions = new McpClientOptions { DiscoverProbeTimeout = Timeout.InfiniteTimeSpan, Capabilities = capabilities };
            server.Client = await McpClient.CreateAsync(transport, clientOptions, cancellationToken: timeout.Token);
            phase = "waiting for the host startup log";
            await server._ready.Task.WaitAsync(timeout.Token);
            return server;
        }
        catch (Exception error)
        {
            string logs = string.Join(Environment.NewLine, server.Errors);
            Exception failure = error is OperationCanceledException && cancellationToken.IsCancellationRequested ? error
                : error is OperationCanceledException && timeout.IsCancellationRequested
                    ? new TimeoutException($"Published host startup timed out after one minute while {phase}.{Environment.NewLine}{logs}", error)
                    : new InvalidOperationException($"Published host startup failed while {phase}.{Environment.NewLine}{logs}", error);
            await FixtureCleanup.RunAsync(failure, server.DisposeClientAsync, server.DisposeHttpAsync, server.WriteStderrAsync);
            throw;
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

        return JsonElement.Parse(body);
    }

    public ValueTask StopAsync(CancellationToken cancellationToken = default)
    {
        if (_stopped)
        {
            return ValueTask.CompletedTask;
        }

        _stopped = true;
        return FixtureCleanup.RunAsync(() => RequestShutdownAsync(cancellationToken), DisposeClientAsync);
    }

    private async ValueTask RequestShutdownAsync(CancellationToken cancellationToken)
    {
        using HttpResponseMessage response = await Http.PostAsync("/_test/stop", null, cancellationToken);
        response.EnsureSuccessStatusCode();
        // Disposing first can complete the session without stdio process details.
        ClientCompletionDetails completion = await Client.Completion
            .WaitAsync(TimeSpan.FromSeconds(10), cancellationToken);
        ExitCode = ((StdioClientCompletionDetails)completion).ExitCode;
    }

    private ValueTask DisposeClientAsync() => Client?.DisposeAsync() ?? ValueTask.CompletedTask;

    private ValueTask DisposeHttpAsync()
    {
        Http.Dispose();
        return ValueTask.CompletedTask;
    }

    private ValueTask WriteStderrAsync() =>
        new(File.WriteAllLinesAsync(Path.ChangeExtension(ShutdownPath, ".stderr.log"), Errors));

    public ValueTask DisposeAsync() => FixtureCleanup.RunAsync(() => StopAsync(), DisposeHttpAsync, WriteStderrAsync);

    private static string HostAssembly(string directory) =>
        Path.Combine(directory, directory == FixtureRoot ? "Epic.CompositionHost.dll" : "Epic.Mcp.Host.dll");

    public static async Task<(int ExitCode, string Error, string Output)> FailedStartAsync(string selection, string? root = null,
        Dictionary<string, string?>? extra = null, CancellationToken cancellationToken = default)
    {
        var start = new ProcessStartInfo(Dotnet) { RedirectStandardInput = true, RedirectStandardOutput = true, RedirectStandardError = true, CreateNoWindow = true };
        start.ArgumentList.Add(HostAssembly(root ?? PublishRoot));
        start.Environment["MCP_MODULES"] = selection; start.Environment.Remove("MCP_MODULE_ROOT");
        start.Environment.Remove("MCP_UI_URL"); start.Environment.Remove("EPIC_FIXTURE");
        if (extra?.ContainsKey("EPIC_DATABASE") != true)
        {
            var database = Path.Combine(PreparedPackages.WorkRoot, Guid.NewGuid() + ".db");
            await TestDatabase.CreateAsync(database, cancellationToken);
            start.Environment["EPIC_DATABASE"] = database;
        }
        if (extra is not null)
        {
            foreach ((string? key, string? value) in extra)
            {
                start.Environment[key] = value;
            }
        }

        string evidence = Path.Combine(PreparedPackages.WorkRoot, Guid.NewGuid() + ".startup");
        return await CaptureFailedStartAsync(start, evidence, cancellationToken);
    }

    /// <summary>
    /// Joins the startup probe and retains its output even when the caller or watchdog stops it.
    /// </summary>
    internal static async Task<(int ExitCode, string Error, string Output)> CaptureFailedStartAsync(
        ProcessStartInfo start, string evidence, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        using System.Diagnostics.Process process = System.Diagnostics.Process.Start(start)
            ?? throw new InvalidOperationException("The startup probe did not create a process.");
        // Keep draining both streams after cancellation so the failure retains the child's last output.
        Task<string> error = process.StandardError.ReadToEndAsync(CancellationToken.None);
        Task<string> output = process.StandardOutput.ReadToEndAsync(CancellationToken.None);
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        timeout.CancelAfter(TimeSpan.FromSeconds(45));
        try
        {
            await process.WaitForExitAsync(timeout.Token);
        }
        catch (Exception errorDuringExit)
        {
            Exception failure = errorDuringExit is OperationCanceledException && !cancellationToken.IsCancellationRequested
                ? new TimeoutException($"The startup probe did not exit within 45 seconds. Evidence prefix is {evidence}.", errorDuringExit)
                : errorDuringExit;
            await FixtureCleanup.RunAsync(failure, KillAndJoinAsync, SaveOutputAsync);
            throw;
        }

        await SaveOutputAsync();
        return (process.ExitCode, await error, await output);

        async ValueTask KillAndJoinAsync()
        {
            if (!process.HasExited)
            {
                try
                {
                    process.Kill(entireProcessTree: true);
                }
                catch (InvalidOperationException) when (process.HasExited)
                {
                    // A child can exit between HasExited and Kill.
                }
            }

            using var shutdown = new CancellationTokenSource(TimeSpan.FromSeconds(10));
            await process.WaitForExitAsync(shutdown.Token);
        }

        ValueTask SaveOutputAsync() => FixtureCleanup.RunAsync(
            () => SaveAsync(error, ".stderr.log"),
            () => SaveAsync(output, ".stdout.log"));

        async ValueTask SaveAsync(Task<string> reader, string suffix)
        {
            string text = await reader.WaitAsync(TimeSpan.FromSeconds(10), CancellationToken.None);
            await File.WriteAllTextAsync(evidence + suffix, text.ReplaceLineEndings("\r\n"), CancellationToken.None);
        }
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
            JsonElement root = document.RootElement;
            if (!root.TryGetProperty("Category", out JsonElement category) || !root.TryGetProperty("State", out JsonElement state))
            {
                return;
            }

            if (category.GetString() == "Microsoft.Hosting.Lifetime" && state.TryGetProperty("address", out JsonElement address))
            {
                Http.BaseAddress = new Uri(address.GetString()!);
            }
            else if (category.GetString() == "Epic.Mcp.Startup" && state.TryGetProperty("ModuleCount", out _))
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
        IList<McpClientResourceTemplate> templates = await ListOrEmptyAsync(() => Client.ListResourceTemplatesAsync());
        IList<McpClientPrompt> prompts = await ListOrEmptyAsync(() => Client.ListPromptsAsync());
        JsonElement probe = await ProbeAsync();
        McpFeature[] declarations = probe.GetProperty("declaredFeatures").EnumerateObject().SelectMany(module => module.Value.EnumerateArray())
            .Select(feature => new Epic.Mcp.McpFeature(feature.GetProperty("kind").GetString()!, feature.GetProperty("name").GetString()!)).ToArray();
        return new(tools.Select(tool => tool.Name).Order(StringComparer.Ordinal).ToArray(),
            resources.Select(resource => resource.Name).Concat(templates.Select(template => template.Name)).Order(StringComparer.Ordinal).ToArray(),
            prompts.Select(prompt => prompt.Name).Order(StringComparer.Ordinal).ToArray(), declarations);
    }
}

internal sealed record DiscoverySnapshot(string[] Tools, string[] Resources, string[] Prompts, Epic.Mcp.McpFeature[] Declarations);

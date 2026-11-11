using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using ModelContextProtocol;
using Xunit;

namespace Epic.Architecture.Tests;

[Trait("Boundary", "Process")]
[Collection(PublishedPackagesCollection.Name)]
public sealed class CompositionTests
{
    public static TheoryData<string, string[]> Compositions => new()
    {
        { "", [] }, { "analysis", ["analysis"] }, { "findings", ["findings"] },
        { "prompt-assistance", ["prompt-assistance"] }, { "analysis,findings", ["analysis", "findings"] },
        { "analysis,prompt-assistance", ["analysis", "prompt-assistance"] },
        { "findings,prompt-assistance", ["findings", "prompt-assistance"] },
        { "analysis,findings,prompt-assistance", ["analysis", "findings", "prompt-assistance"] }
    };

    /// <summary>
    /// The fresh-process snapshot checks one composition outcome across its advertised surfaces.
    /// </summary>
    [Theory, MemberData(nameof(Compositions)), Trait("Requirement", "composition-discovery")]
    public async Task Discover_SelectedComposition_AdvertisesExactPrimitiveInventory(string selection, string[] modules)
    {
        await using var server = await ServerProcess.StartAsync(selection);

        var snapshot = await server.DiscoverAsync();

        Assert.Equal(modules.SelectMany(module => CompositionCases.Tools[module]).Order(StringComparer.Ordinal), snapshot.Tools);
        Assert.Equal(modules.Select(module => CompositionCases.Resources[module]).Order(StringComparer.Ordinal), snapshot.Resources);
        Assert.Equal(modules.Contains("prompt-assistance") ? ["prompt_improve"] : Array.Empty<string>(), snapshot.Prompts);
        Assert.Equal(snapshot.Tools, snapshot.Declarations.Where(feature => feature.Kind == "tool").Select(feature => feature.Name).Order(StringComparer.Ordinal));
        Assert.Equal(snapshot.Resources, snapshot.Declarations.Where(feature => feature.Kind == "resource").Select(feature => feature.Name).Order(StringComparer.Ordinal));
        Assert.Equal(snapshot.Prompts, snapshot.Declarations.Where(feature => feature.Kind == "prompt").Select(feature => feature.Name).Order(StringComparer.Ordinal));
    }

    [Theory, MemberData(nameof(Compositions)), Trait("Requirement", "composition-isolation")]
    public async Task Probe_SelectedComposition_LoadsOnlySelectedModulesAndInitializesOnce(string selection, string[] modules)
    {
        await using var server = await ServerProcess.StartAsync(selection);

        var probe = await server.ProbeAsync();

        var contexts = probe.GetProperty("contexts").EnumerateArray().ToArray();
        var allAssemblies = contexts.SelectMany(context => context.GetProperty("assemblies").EnumerateArray()).Select(assembly => assembly.GetProperty("name").GetString()).ToArray();
        Assert.Equal(modules.Select(module => CompositionCases.Assemblies[module]).Order(StringComparer.Ordinal),
            allAssemblies.Where(name => CompositionCases.Assemblies.Values.Contains(name!)).Order(StringComparer.Ordinal));
        Assert.Equal(modules.Select(module => "module:" + module).Order(StringComparer.Ordinal),
            contexts.Where(context => context.GetProperty("name").GetString()!.StartsWith("module:", StringComparison.Ordinal)).Select(context => context.GetProperty("name").GetString()).Order(StringComparer.Ordinal));
        Assert.All(contexts.Where(context => context.GetProperty("name").GetString()!.StartsWith("module:", StringComparison.Ordinal)),
            context => Assert.False(context.GetProperty("isCollectible").GetBoolean()));
        Assert.Equal(modules.Select(module => new KeyValuePair<string, int>(module, 1)),
            probe.GetProperty("initializationCounts").EnumerateObject().OrderBy(item => item.Name, StringComparer.Ordinal).Select(item => new KeyValuePair<string, int>(item.Name, item.Value.GetInt32())));
        Assert.Equal(modules, probe.GetProperty("serviceRegistrationCounts").EnumerateObject().Select(item => item.Name).Order(StringComparer.Ordinal));
        Assert.All(probe.GetProperty("serviceRegistrationCounts").EnumerateObject(), item => Assert.True(item.Value.GetInt32() > 0));
        Assert.Equal(1, allAssemblies.Count(name => name == "Epic.Mcp"));
        Assert.DoesNotContain(contexts.Single(context => context.GetProperty("name").GetString() == "Default").GetProperty("assemblies").EnumerateArray(),
            assembly => CompositionCases.Assemblies.Values.Contains(assembly.GetProperty("name").GetString()!));
    }

    [Theory, MemberData(nameof(Compositions)), Trait("Requirement", "composition-capabilities")]
    public async Task GetCapabilities_SelectedComposition_ReturnsExactAuthorizedActions(string selection, string[] modules)
    {
        await using var server = await ServerProcess.StartAsync(selection);

        var result = await server.Http.GetFromJsonAsync<JsonElement>("/api/capabilities");

        Assert.True(result.GetProperty("ready").GetBoolean());
        Assert.Equal(modules, result.GetProperty("modules").EnumerateArray().Select(value => value.GetString()));
        Assert.Equal(modules.SelectMany(module => CompositionCases.Actions[module]).Order(StringComparer.Ordinal),
            result.GetProperty("actions").EnumerateArray().Select(value => value.GetString()));
    }

    [Fact, Trait("Requirement", "composition-capabilities")]
    public async Task HttpActions_MixedComposition_AdvertisesOnlyDispatchableActions()
    {
        await using var server = await ServerProcess.StartAsync("analysis,findings,index,prompt-assistance,workspace");

        var result = await server.Http.GetFromJsonAsync<JsonElement>("/api/capabilities");
        var actions = result.GetProperty("actions").EnumerateArray().Select(value => value.GetString()!).ToArray();
        Assert.Equal(new[] { "analysis", "findings", "index", "prompt-assistance", "workspace" },
            result.GetProperty("modules").EnumerateArray().Select(value => value.GetString()));
        Assert.Equal(CompositionCases.Actions.Values.SelectMany(value => value).Order(StringComparer.Ordinal), actions);

        foreach (var action in actions)
        {
            object input = action switch
            {
                "analysis.analyze" => CompositionCases.ValidArguments("analysis_analyze_code")["request"]!,
                "analysis.result.read" or "findings.read" => new { id = "unknown" },
                "findings.register" => CompositionCases.ValidArguments("findings_register")["request"]!,
                "findings.query" or "prompt.metrics.read" => new { },
                "prompt.select-instruction" or "prompt.evaluate" or "prompt.improve" =>
                    new { prompt = "Verify the required behavior and return the requested output." },
                _ => throw new InvalidOperationException($"Missing HTTP test input for {action}.")
            };
            using var response = await server.ActionAsync(action, input);
            Assert.True(response.StatusCode == HttpStatusCode.OK, $"HTTP action '{action}' returned {response.StatusCode}.");
        }

        foreach (var action in new[] { "workspace.read", "workspace.write", "index.read", "index.write" })
        {
            using var response = await server.ActionAsync(action, new { });
            Assert.Equal(HttpStatusCode.NotFound, response.StatusCode);
        }

        var tools = await server.Client.ListToolsAsync();
        Assert.Contains(tools, tool => tool.Name == "workspace_model_get");
        Assert.Contains(tools, tool => tool.Name == "index_catalog");
    }

    [Theory, Trait("Requirement", "disabled-calls")]
    [InlineData("analysis")] [InlineData("findings")] [InlineData("prompt-assistance")]
    public async Task CallToolAsync_UnselectedModule_RejectsValidRequestWithoutLoadingAssembly(string module)
    {
        await using var server = await ServerProcess.StartAsync("");
        var name = CompositionCases.Tools[module][0];
        var arguments = CompositionCases.ValidArguments(name);

        var error = await Assert.ThrowsAsync<McpProtocolException>(() => server.Client.CallToolAsync(name, arguments).AsTask());

        Assert.Equal(McpErrorCode.MethodNotFound, error.ErrorCode);
        Assert.DoesNotContain(CompositionCases.Assemblies[module], (await server.ProbeAsync()).ToString(), StringComparison.Ordinal);
    }

    [Theory, Trait("Requirement", "disabled-calls")]
    [InlineData("analysis.analyze", "analysis_analyze_code")] [InlineData("findings.register", "findings_register")] [InlineData("prompt.evaluate", "prompt_evaluate")]
    public async Task PostAction_UnselectedCapability_ReturnsNotFound(string action, string tool)
    {
        await using var server = await ServerProcess.StartAsync("");

        using var response = await server.ActionAsync(action, CompositionCases.ValidArguments(tool)["request"]!);

        Assert.Equal(HttpStatusCode.NotFound, response.StatusCode);
    }

    [Theory, Trait("Requirement", "composition-capabilities")]
    [InlineData("", HttpStatusCode.NotFound)] [InlineData("prompt-assistance", HttpStatusCode.OK)]
    public async Task GetDashboard_ModuleSelection_ControlsAssetAvailability(string selection, HttpStatusCode expected)
    {
        await using var server = await ServerProcess.StartAsync(selection);

        using var response = await server.Http.GetAsync("/ui/prompt/efficiency.js");

        Assert.Equal(expected, response.StatusCode);
    }

    [Theory, Trait("Requirement", "selection")]
    [InlineData(null)] [InlineData("")] [InlineData("  ")]
    public async Task Start_BlankSelection_ReachesCoreReadiness(string? value)
    {
        await using var server = await ServerProcess.StartAsync(value);

        var result = await server.ProbeAsync();

        Assert.True(result.GetProperty("ready").GetBoolean());
        Assert.Empty(result.GetProperty("initializationCounts").EnumerateObject());
    }

    [Theory, Trait("Requirement", "startup-failures")]
    [InlineData("typo", "MOD001")] [InlineData("analysis,analysis", "MOD002")] [InlineData("analysis,,findings", "MOD003")]
    public async Task Start_InvalidSelection_ExitsBeforeProtocolOutput(string value, string code)
    {
        var root = Path.Combine(ServerProcess.PublishRoot, "modules");

        var result = await ServerProcess.FailedStartAsync(value, root);

        Assert.Equal(1, result.ExitCode);
        Assert.StartsWith(code + ":", result.Error, StringComparison.Ordinal);
        Assert.Empty(result.Output);
    }
}

using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Epic.Testing;
using ModelContextProtocol;
using ModelContextProtocol.Client;
using ModelContextProtocol.Protocol;
using Xunit;

namespace Epic.Process.Tests;

[Trait("Boundary", "Process")]
[Collection(PreparedPackagesCollection.Name)]
public sealed class CompositionTests
{
    public static TheoryData<string, string[]> Compositions => new()
    {
        { "", ["workspace"] },
        { "workspace-catalog", ["workspace", "workspace-catalog"] },
        { "reviews,workspace-catalog", ["workspace", "workspace-catalog", "reviews"] },
        { "index", ["workspace", "index"] },
        { "index,reviews,workspace-catalog", ["workspace", "index", "workspace-catalog", "reviews"] }
    };

    /// <summary>
    /// The fresh-process snapshot checks one composition outcome across its advertised surfaces.
    /// </summary>
    [Theory, MemberData(nameof(Compositions)), Trait("Requirement", "composition-discovery")]
    public async Task Discover_SelectedComposition_AdvertisesExactPrimitiveInventory(string selection, string[] modules)
    {
        await using ServerProcess server = await ServerProcess.StartAsync(selection);

        DiscoverySnapshot snapshot = await server.DiscoverAsync();

        Assert.Equal(modules.SelectMany(module => CompositionCases.Tools[module]).Order(StringComparer.Ordinal), snapshot.Tools);
        Assert.Equal(modules.SelectMany(module => CompositionCases.Resources[module]).Order(StringComparer.Ordinal), snapshot.Resources);
        Assert.Empty(snapshot.Prompts);
        Assert.Equal(snapshot.Tools, snapshot.Declarations.Where(feature => feature.Kind == "tool").Select(feature => feature.Name).Order(StringComparer.Ordinal));
        Assert.Equal(snapshot.Resources, snapshot.Declarations.Where(feature => feature.Kind == "resource").Select(feature => feature.Name).Order(StringComparer.Ordinal));
        Assert.Equal(snapshot.Prompts, snapshot.Declarations.Where(feature => feature.Kind == "prompt").Select(feature => feature.Name).Order(StringComparer.Ordinal));
    }

    [Theory, Trait("Requirement", "pull-request-review-boundaries")]
    [InlineData("reviews,workspace-catalog", true)]
    [InlineData("workspace", false)]
    [InlineData("reviews,workspace,workspace-catalog", true)]
    public async Task Reviews_ModuleSelection_ControlsOwnershipAndChecksScopeBeforeProviderAccess(string selection, bool available)
    {
        await using ServerProcess server = await ServerProcess.StartAsync(selection);
        IList<McpClientTool> tools = await server.Client.ListToolsAsync();
        Assert.DoesNotContain(tools, tool => tool.Name is "workspace_review_catalog" or "workspace_pull_request_review" or "workspace_pull_request_detail");
        var reviewNames = new[] { "reviews_list", "reviews_pull_request_review", "reviews_pull_request_detail" };
        Assert.Equal(available, tools.Any(tool => tool.Name == "reviews_catalog"));
        foreach (var name in reviewNames)
        {
            Assert.Equal(available, tools.Any(tool => tool.Name == name));
        }

        if (!available)
        {
            return;
        }

        var workspaceId = Guid.NewGuid();
        CallToolResult catalog = await server.Client.CallToolAsync("reviews_catalog", new Dictionary<string, object?> { ["workspaceId"] = workspaceId });
        Assert.False(catalog.IsError == true);
        Assert.Empty(catalog.StructuredContent!.Value.GetProperty("repositories").EnumerateArray());
        CallToolResult listed = await server.Client.CallToolAsync("reviews_list",
            new Dictionary<string, object?> { ["workspaceId"] = workspaceId });
        Assert.False(listed.IsError == true);
        Assert.Empty(listed.StructuredContent!.Value.GetProperty("reviews").EnumerateArray());
        foreach (var name in reviewNames.Skip(1))
        {
            CallToolResult result = await server.Client.CallToolAsync(name, new Dictionary<string, object?>
            {
                ["workspaceId"] = workspaceId,
                ["repositoryId"] = Guid.NewGuid(),
                ["identity"] = new { repository = new { provider = "test", organization = "team", nativeRepositoryId = "repo" }, reference = "external:42" }
            });
            Assert.True(result.IsError);
            Assert.Equal("The repository is not registered in this workspace.",
                Assert.IsType<ModelContextProtocol.Protocol.TextContentBlock>(Assert.Single(result.Content)).Text);
        }
    }

    /// <summary>
    /// Strict owner admission must preserve settings discovery in every supported module selection.
    /// </summary>
    /// <param name="selection">The optional modules selected beside mandatory Workspace.</param>
    /// <param name="modules">The expected dependency-ordered modules for this selection.</param>
    [Theory, MemberData(nameof(Compositions)), Trait("Requirement", "owner-settings-storage")]
    public async Task Settings_DiscoveryPublishesOneConnectorPageAcrossSelectedModules(string selection, string[] modules)
    {
        await using ServerProcess server = await ServerProcess.StartAsync(selection);
        JsonElement probe = await server.ProbeAsync();
        Assert.Equal(modules.Order(StringComparer.Ordinal),
            probe.GetProperty("initializationCounts").EnumerateObject().Select(module => module.Name).Order(StringComparer.Ordinal));
        CallToolResult result = await server.Client.CallToolAsync("settings_pages_list");
        Assert.False(result.IsError == true);
        JsonElement[] pages = result.StructuredContent!.Value.GetProperty("pages").EnumerateArray().ToArray();
        Assert.Equal(new[] { "connector.ado", "workspace.context" }, pages.Select(page => page.GetProperty("id").GetString()));
        JsonElement page = Assert.Single(pages, page => page.GetProperty("id").GetString() == "connector.ado");
        Assert.Equal("connector.ado.settings.read", page.GetProperty("readAction").GetString());
        Assert.Equal("connector.ado.settings.write", page.GetProperty("saveAction").GetString());
        Assert.Equal(3, page.GetProperty("fields").GetArrayLength());
    }

    [Fact, Trait("Requirement", "workspace-catalog-contracts")]
    public async Task CatalogPort_IsAvailableToIndexWithoutExposingTheCatalogTool()
    {
        await using ServerProcess server = await ServerProcess.StartAsync("index");
        IList<McpClientTool> tools = await server.Client.ListToolsAsync();
        Assert.Contains(tools, tool => tool.Name == "index_catalog");
        Assert.DoesNotContain(tools, tool => tool.Name == "workspace_catalog");
        CallToolResult result = await server.Client.CallToolAsync("index_catalog");
        Assert.False(result.IsError == true);
        Assert.Empty(result.StructuredContent!.Value.GetProperty("workspaces").EnumerateArray());
    }

    [Theory, MemberData(nameof(Compositions)), Trait("Requirement", "composition-isolation")]
    public async Task Probe_SelectedComposition_RegistersAndInitializesSelectedFeaturesOnce(string selection, string[] modules)
    {
        await using ServerProcess server = await ServerProcess.StartAsync(selection);

        JsonElement probe = await server.ProbeAsync();

        Assert.Equal(modules.Select(module => new KeyValuePair<string, int>(module, 1)).OrderBy(item => item.Key, StringComparer.Ordinal),
            probe.GetProperty("initializationCounts").EnumerateObject().OrderBy(item => item.Name, StringComparer.Ordinal).Select(item => new KeyValuePair<string, int>(item.Name, item.Value.GetInt32())));
        Assert.Equal(modules.Order(StringComparer.Ordinal), probe.GetProperty("serviceRegistrationCounts").EnumerateObject().Select(item => item.Name).Order(StringComparer.Ordinal));
        Assert.Equal("workspace", probe.GetProperty("initializationCounts").EnumerateObject().First().Name);

    }

    [Theory, MemberData(nameof(Compositions)), Trait("Requirement", "composition-capabilities")]
    public async Task GetCapabilities_SelectedComposition_ReturnsExactAuthorizedActions(string selection, string[] modules)
    {
        await using ServerProcess server = await ServerProcess.StartAsync(selection);

        JsonElement result = await server.Http.GetFromJsonAsync<JsonElement>("/api/capabilities");

        Assert.True(result.GetProperty("ready").GetBoolean());
        Assert.Equal(modules, result.GetProperty("modules").EnumerateArray().Select(value => value.GetString()));
        Assert.Equal(modules.SelectMany(module => CompositionCases.Actions[module]).Order(StringComparer.Ordinal),
            result.GetProperty("actions").EnumerateArray().Select(value => value.GetString()));
    }

    [Fact, Trait("Requirement", "composition-capabilities")]
    public async Task HttpActions_MixedComposition_AdvertisesOnlyDispatchableActions()
    {
        await using ServerProcess server = await ServerProcess.StartAsync("index,reviews,workspace,workspace-catalog", seedCatalog: true);

        JsonElement result = await server.Http.GetFromJsonAsync<JsonElement>("/api/capabilities");
        var actions = result.GetProperty("actions").EnumerateArray().Select(value => value.GetString()!).ToArray();
        Assert.Equal(new[] { "workspace", "index", "workspace-catalog", "reviews" },
            result.GetProperty("modules").EnumerateArray().Select(value => value.GetString()));
        Assert.Equal(CompositionCases.Actions.Values.SelectMany(value => value).Order(StringComparer.Ordinal), actions);

        foreach (var action in actions)
        {
            object input = action switch
            {
                "reviews.read" => new { id = "unknown" },
                "reviews.register" => CompositionCases.ValidArguments("findings_register")["request"]!,
                "reviews.query" => new { },
                _ => throw new InvalidOperationException($"Missing HTTP test input for {action}.")
            };
            using HttpResponseMessage response = await server.ActionAsync(action, input);
            Assert.True(response.StatusCode == HttpStatusCode.OK, $"HTTP action '{action}' returned {response.StatusCode}.");
        }

        foreach (var action in new[] { "workspace.read", "workspace.write", "index.read", "index.write" })
        {
            using HttpResponseMessage response = await server.ActionAsync(action, new { });
            Assert.Equal(HttpStatusCode.NotFound, response.StatusCode);
        }

        IList<McpClientTool> tools = await server.Client.ListToolsAsync();
        Assert.Contains(tools, tool => tool.Name == "index_catalog");
    }

    [Theory, Trait("Requirement", "disabled-calls")]
    [InlineData("reviews")]
    [InlineData("index")]
    public async Task CallToolAsync_UnselectedModule_RejectsValidRequestWithoutInitializingServices(string module)
    {
        await using ServerProcess server = await ServerProcess.StartAsync("");
        var name = CompositionCases.Tools[module][0];
        Dictionary<string, object?> arguments = CompositionCases.ValidArguments(name);

        McpProtocolException error = await Assert.ThrowsAsync<McpProtocolException>(() => server.Client.CallToolAsync(name, arguments).AsTask());

        Assert.Equal(McpErrorCode.InvalidParams, error.ErrorCode);
        JsonElement initialized = (await server.ProbeAsync()).GetProperty("initializationCounts");
        Assert.False(initialized.TryGetProperty(module, out _));
    }

    [Theory, Trait("Requirement", "disabled-calls")]
    [InlineData("reviews.register", "findings_register")]
    public async Task PostAction_UnselectedCapability_ReturnsNotFound(string action, string tool)
    {
        await using ServerProcess server = await ServerProcess.StartAsync("");

        using HttpResponseMessage response = await server.ActionAsync(action, CompositionCases.ValidArguments(tool)["request"]!);

        Assert.Equal(HttpStatusCode.NotFound, response.StatusCode);
    }


    [Theory, Trait("Requirement", "selection")]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("  ")]
    public async Task Start_BlankSelection_InitializesOnlyWorkspaceAndOffersSetup(string? value)
    {
        await using ServerProcess server = await ServerProcess.StartAsync(value);

        JsonElement result = await server.ProbeAsync();

        Assert.True(result.GetProperty("ready").GetBoolean());
        JsonProperty initialized = Assert.Single(result.GetProperty("initializationCounts").EnumerateObject());
        Assert.Equal("workspace", initialized.Name);
        Assert.Equal(1, initialized.Value.GetInt32());
        CallToolResult setup = await server.Client.CallToolAsync("create_workspace");
        Assert.False(setup.IsError == true);
        Assert.Equal("setup", setup.StructuredContent!.Value.GetProperty("mode").GetString());
    }

    [Theory, Trait("Requirement", "startup-failures")]
    [InlineData("typo", "MOD001")]
    [InlineData("prompt-assistance", "MOD001")]
    [InlineData("analysis", "MOD001")]
    [InlineData("reviews,reviews", "MOD002")]
    [InlineData("reviews,,index", "MOD003")]
    public async Task Start_InvalidSelection_ExitsBeforeProtocolOutput(string value, string code)
    {
        var root = ServerProcess.PublishRoot;

        (int ExitCode, string Error, string Output) result = await ServerProcess.FailedStartAsync(value, root);

        Assert.Equal(1, result.ExitCode);
        Assert.StartsWith(code + ":", result.Error, StringComparison.Ordinal);
        Assert.Empty(result.Output);
    }
}

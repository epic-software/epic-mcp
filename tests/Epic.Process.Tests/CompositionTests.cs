using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Epic.Testing;
using ModelContextProtocol;
using ModelContextProtocol.Client;
using ModelContextProtocol.Protocol;

namespace Epic.Process.Tests;

/// <summary>
/// Exercises published host composition, startup and capability dispatch through stdio and loopback HTTP.
/// </summary>
[Property("Boundary", "Process")]
[ParallelGroup("Published hosts")]
public sealed class CompositionTests
{
    private static string Sut => ServerProcess.PublishRoot;

    /// <summary>Only a connected app reaches private review data and the approval command.</summary>
    [Test]
    [EpicRequirement("connected-review-execution")]
    [Arguments(true)]
    [Arguments(false)]
    public async Task LiveReview_RequiresConnectedApp(bool app)
    {
        var settings = new Dictionary<string, string?>
        {
            ["EPIC_HOSTED_URL"] = "https://epic.invalid",
            ["EPIC_HOSTED_CLIENT_ID"] = "client-one",
            ["OPENAI_API_KEY"] = null
        };
        await using ServerProcess server = await ServerProcess.StartAsync("reviews,workspace-catalog", Sut, settings,
            app ? ServerProcess.AppsClient : null);
        IList<McpClientTool> tools = await server.Client.ListToolsAsync();
        foreach (string name in new[] { "reviews_live_read", "reviews_live_apply" })
        {
            McpClientTool? tool = tools.SingleOrDefault(x => x.Name == name);
            await Assert.That(tool != null).IsEqualTo(app);
            if (app)
            {
                await Assert.That(tool!.ProtocolTool.Meta!["ui"]!["visibility"]!.AsArray().Single()!.GetValue<string>()).IsEqualTo("app");
            }
        }
    }

    public static IEnumerable<Func<(string, string[])>> Compositions() =>
    [
        () => ("", ["workspace"]),
        () => ("index", ["workspace", "index"]),
        () => ("index,reviews,workspace-catalog", ["workspace", "index", "workspace-catalog", "reviews"])
    ];

    /// <summary>
    /// Checks the read-only surfaces of one freshly started module composition.
    /// </summary>
    [Test, MethodDataSource(nameof(Compositions))]
    [Property("Requirement", "composition-discovery")]
    [Property("Requirement", "owner-settings-storage")]
    [Property("Requirement", "composition-isolation")]
    [Property("Requirement", "composition-capabilities")]
    public async Task Start_SelectedComposition_ExposesMatchingDiscoveryAndCapabilities(string selection, string[] modules)
    {
        // Arrange
        await using ServerProcess server = await ServerProcess.StartAsync(selection, Sut, capabilities: ServerProcess.AppsClient);

        JsonElement probe = await server.ProbeAsync();

        // Act
        IEnumerable<KeyValuePair<string, int>> actual = probe.GetProperty("initializationCounts").EnumerateObject().OrderBy(item => item.Name, StringComparer.Ordinal).Select(item => new KeyValuePair<string, int>(item.Name, item.Value.GetInt32()));

        // Assert
        await Assert.That(actual).IsEquivalentTo(modules.Select(module => new KeyValuePair<string, int>(module, 1)).OrderBy(item => item.Key, StringComparer.Ordinal), CollectionOrdering.Matching);
        await Assert.That(probe.GetProperty("serviceRegistrationCounts").EnumerateObject().Select(item => item.Name).Order(StringComparer.Ordinal)).IsEquivalentTo(modules.Order(StringComparer.Ordinal), CollectionOrdering.Matching);
        await Assert.That(probe.GetProperty("initializationCounts").EnumerateObject().First().Name).IsEqualTo("workspace");

        DiscoverySnapshot snapshot = await server.DiscoverAsync();

        await Assert.That(snapshot.Tools).IsEquivalentTo(modules.SelectMany(module => CompositionCases.Tools[module]).Order(StringComparer.Ordinal), CollectionOrdering.Matching);
        await Assert.That(snapshot.Resources).IsEquivalentTo(modules.SelectMany(module => CompositionCases.Resources[module]).Order(StringComparer.Ordinal), CollectionOrdering.Matching);
        await Assert.That(snapshot.Prompts).IsEquivalentTo(modules.SelectMany(module => CompositionCases.Prompts[module]).Order(StringComparer.Ordinal), CollectionOrdering.Matching);
        await Assert.That(snapshot.Declarations.Where(feature => feature.Kind == "tool").Select(feature => feature.Name).Order(StringComparer.Ordinal)).IsEquivalentTo(snapshot.Tools, CollectionOrdering.Matching);
        await Assert.That(snapshot.Declarations.Where(feature => feature.Kind == "resource").Select(feature => feature.Name).Order(StringComparer.Ordinal)).IsEquivalentTo(snapshot.Resources, CollectionOrdering.Matching);
        await Assert.That(snapshot.Declarations.Where(feature => feature.Kind == "prompt").Select(feature => feature.Name).Order(StringComparer.Ordinal)).IsEquivalentTo(snapshot.Prompts, CollectionOrdering.Matching);
        if (modules.Contains("reviews", StringComparer.Ordinal))
        {
            IList<McpClientTool> tools = await server.Client.ListToolsAsync();
            McpClientTool launcher = tools.Single(tool => tool.Name == "epic_open");
            McpClientTool worktree = tools.Single(tool => tool.Name == "reviews_pull_request_worktree");
            await Assert.That(worktree.ProtocolTool.Meta?["ui"]?["resourceUri"]?.GetValue<string>())
                .IsEqualTo(launcher.ProtocolTool.Meta?["ui"]?["resourceUri"]?.GetValue<string>());
            await Assert.That(worktree.ProtocolTool.Meta!["ui"]!["visibility"]!.AsArray().Select(value => value!.GetValue<string>()))
                .IsEquivalentTo(new[] { "model", "app" }, CollectionOrdering.Matching);
        }

        CallToolResult settings = await server.Client.CallToolAsync("settings_pages_list");
        await Assert.That(settings.IsError == true).IsFalse();
        JsonElement[] pages = settings.StructuredContent!.Value.GetProperty("pages").EnumerateArray().ToArray();
        await Assert.That(pages.Select(page => page.GetProperty("id").GetString()!)).IsEquivalentTo(new[] { "connector.ado", "workspace.folder", "workspace.context" }, CollectionOrdering.Matching);
        JsonElement page = await Assert.That(pages.Where(page => page.GetProperty("id").GetString() == "connector.ado")).HasSingleItem();
        await Assert.That(page.GetProperty("readAction").GetString()).IsEqualTo("connector.ado.settings.read");
        await Assert.That(page.GetProperty("saveAction").GetString()).IsEqualTo("connector.ado.settings.write");
        await Assert.That(page.GetProperty("fields").GetArrayLength()).IsEqualTo(3);

        JsonElement capabilities = await server.Http.GetFromJsonAsync<JsonElement>("/api/capabilities");

        await Assert.That(capabilities.GetProperty("ready").GetBoolean()).IsTrue();
        await Assert.That(capabilities.GetProperty("modules").EnumerateArray().Select(value => value.GetString()!)).IsEquivalentTo(modules, CollectionOrdering.Matching);
        await Assert.That(capabilities.GetProperty("actions").EnumerateArray().Select(value => value.GetString()!)).IsEquivalentTo(modules.SelectMany(module => CompositionCases.Actions[module]).Order(StringComparer.Ordinal), CollectionOrdering.Matching);
    }

    /// <summary>
    /// Checks Reviews tool ownership and refusal before provider access for an unassigned repository.
    /// </summary>
    [Test, Property("Requirement", "pull-request-review-boundaries")]
    [Arguments("reviews,workspace-catalog", true)]
    [Arguments("workspace", false)]
    public async Task Reviews_ModuleSelection_ControlsOwnershipAndChecksScopeBeforeProviderAccess(string selection, bool available)
    {
        // Arrange
        await using ServerProcess server = await ServerProcess.StartAsync(selection, Sut);

        // Act
        IList<McpClientTool> tools = await server.Client.ListToolsAsync();

        // Assert
        await Assert.That(tools).DoesNotContain(tool => tool.Name is "workspace_review_catalog" or "workspace_pull_request_review" or "workspace_pull_request_detail");
        var reviewNames = new[] { "reviews_list", "reviews_pull_request_review", "reviews_pull_request_detail", "reviews_pull_request_worktree" };
        await Assert.That(tools.Any(tool => tool.Name == "reviews_catalog")).IsEqualTo(available);
        foreach (var name in reviewNames)
        {
            await Assert.That(tools.Any(tool => tool.Name == name)).IsEqualTo(available);
        }

        if (!available)
        {
            return;
        }

        var workspaceId = Guid.NewGuid();
        CallToolResult catalog = await server.Client.CallToolAsync("reviews_catalog", new Dictionary<string, object?> { ["workspaceId"] = workspaceId });
        await Assert.That(catalog.IsError == true).IsFalse();
        await Assert.That(catalog.StructuredContent!.Value.GetProperty("repositories").EnumerateArray()).IsEmpty();
        CallToolResult listed = await server.Client.CallToolAsync("reviews_list",
            new Dictionary<string, object?> { ["workspaceId"] = workspaceId });
        await Assert.That(listed.IsError == true).IsFalse();
        await Assert.That(listed.StructuredContent!.Value.GetProperty("reviews").EnumerateArray()).IsEmpty();
        foreach (var name in reviewNames.Skip(1))
        {
            CallToolResult result = await server.Client.CallToolAsync(name, new Dictionary<string, object?>
            {
                ["workspaceId"] = workspaceId,
                ["repositoryId"] = Guid.NewGuid(),
                ["identity"] = new { repository = new { provider = "test", organization = "team", nativeRepositoryId = "repo" }, reference = "external:42" }
            });
            await Assert.That(result.IsError).IsTrue();
            await Assert.That(((await Assert.That(result.Content.Single()).IsTypeOf<ModelContextProtocol.Protocol.TextContentBlock>())!).Text).IsEqualTo("The repository is not registered in this workspace.");
        }
    }

    [Test, Property("Requirement", "workspace-catalog-contracts")]
    public async Task CatalogPort_IsAvailableToIndexWithoutExposingTheCatalogTool()
    {
        // Arrange
        await using ServerProcess server = await ServerProcess.StartAsync("index", Sut);

        // Act
        IList<McpClientTool> tools = await server.Client.ListToolsAsync();

        // Assert
        await Assert.That(tools).Contains(tool => tool.Name == "index_catalog");
        await Assert.That(tools).DoesNotContain(tool => tool.Name == "workspace_catalog");
        CallToolResult result = await server.Client.CallToolAsync("index_catalog");
        await Assert.That(result.IsError == true).IsFalse();
        await Assert.That(result.StructuredContent!.Value.GetProperty("workspaces").EnumerateArray()).IsEmpty();
    }

    [Test, Property("Requirement", "composition-capabilities")]
    public async Task HttpActions_MixedComposition_AdvertisesOnlyDispatchableActions()
    {
        // Arrange
        await using ServerProcess server = await ServerProcess.StartAsync("index,reviews,workspace,workspace-catalog", Sut, seedCatalog: true);

        JsonElement result = await server.Http.GetFromJsonAsync<JsonElement>("/api/capabilities");

        // Act
        var actions = result.GetProperty("actions").EnumerateArray().Select(value => value.GetString()!).ToArray();

        // Assert
        await Assert.That(result.GetProperty("modules").EnumerateArray().Select(value => value.GetString()!)).IsEquivalentTo(new[] { "workspace", "index", "workspace-catalog", "reviews" }, CollectionOrdering.Matching);
        await Assert.That(actions).IsEquivalentTo(CompositionCases.Actions.Values.SelectMany(value => value).Order(StringComparer.Ordinal), CollectionOrdering.Matching);

        object registration = CompositionCases.ValidArguments("reviews_finding_register")["request"]!;
        using HttpResponseMessage registered = await server.ActionAsync("reviews.register", registration);
        await Assert.That(registered.StatusCode).IsEqualTo(HttpStatusCode.OK);
        JsonElement finding = await registered.Content.ReadFromJsonAsync<JsonElement>();
        string? id = finding.GetProperty("id").GetString();

        foreach (var action in actions)
        {
            object input = action switch
            {
                "reviews.read" => new { id },
                "reviews.register" => registration,
                "reviews.query" => new { },
                _ => throw new InvalidOperationException($"Missing HTTP test input for {action}.")
            };
            using HttpResponseMessage response = await server.ActionAsync(action, input);
            await Assert.That(response.StatusCode == HttpStatusCode.OK).IsTrue().Because($"HTTP action '{action}' returned {response.StatusCode}.");
        }

        foreach (var action in new[] { "workspace.read", "workspace.write", "workspace.checkout", "index.read", "index.write", "index.share" })
        {
            using HttpResponseMessage response = await server.ActionAsync(action, new { });
            await Assert.That(response.StatusCode).IsEqualTo(HttpStatusCode.NotFound);
        }

        IList<McpClientTool> tools = await server.Client.ListToolsAsync();
        await Assert.That(tools).Contains(tool => tool.Name == "index_catalog");
    }

    [Test, Property("Requirement", "disabled-calls")]
    [Arguments("reviews")]
    [Arguments("index")]
    public async Task CallToolAsync_UnselectedModule_RejectsValidRequestWithoutInitializingServices(string module)
    {
        // Arrange
        await using ServerProcess server = await ServerProcess.StartAsync("", Sut);
        var name = CompositionCases.Tools[module][0];
        Dictionary<string, object?> arguments = CompositionCases.ValidArguments(name);

        // Act
        Func<Task> act = () => server.Client.CallToolAsync(name, arguments).AsTask();

        // Assert
        McpProtocolException error = (await Assert.That(act).ThrowsExactly<McpProtocolException>())!;

        await Assert.That(error.ErrorCode).IsEqualTo(McpErrorCode.InvalidParams);
        JsonElement initialized = (await server.ProbeAsync()).GetProperty("initializationCounts");
        await Assert.That(initialized.TryGetProperty(module, out _)).IsFalse();
    }

    [Test, Property("Requirement", "disabled-calls")]
    [Arguments("reviews.register", "reviews_finding_register")]
    public async Task PostAction_UnselectedCapability_ReturnsNotFound(string action, string tool)
    {
        // Arrange
        await using ServerProcess server = await ServerProcess.StartAsync("", Sut);

        // Act
        using HttpResponseMessage response = await server.ActionAsync(action, CompositionCases.ValidArguments(tool)["request"]!);

        // Assert
        await Assert.That(response.StatusCode).IsEqualTo(HttpStatusCode.NotFound);
    }


    [Test, Property("Requirement", "selection")]
    [Arguments(null)]
    public async Task Start_BlankSelection_InitializesOnlyWorkspaceAndOffersSetup(string? value)
    {
        // Arrange
        await using ServerProcess server = await ServerProcess.StartAsync(value, Sut);

        // Act
        JsonElement result = await server.ProbeAsync();

        // Assert
        await Assert.That(result.GetProperty("ready").GetBoolean()).IsTrue();
        JsonProperty initialized = await Assert.That(result.GetProperty("initializationCounts").EnumerateObject()).HasSingleItem();
        await Assert.That(initialized.Name).IsEqualTo("workspace");
        await Assert.That(initialized.Value.GetInt32()).IsEqualTo(1);
        CallToolResult setup = await server.Client.CallToolAsync("workspace_create");
        await Assert.That(setup.IsError == true).IsFalse();
        await Assert.That(setup.StructuredContent!.Value.GetProperty("mode").GetString()).IsEqualTo("setup");
    }

    /// <summary>
    /// A host address that cannot be used stops the start. Local Epic does not fall back to its own Index data.
    /// </summary>
    [Test, Property("Requirement", "REQ-C07")]
    [Arguments("http://epic.test", "client-one")]
    [Arguments("https://epic.test/base", "client-one")]
    [Arguments("https://epic.test", null)]
    public async Task Start_HostSettingsThatCannotBeUsed_ExitsBeforeProtocolOutput(string address, string? clientId)
    {
        // Arrange
        var settings = new Dictionary<string, string?> { ["EPIC_HOSTED_URL"] = address, ["EPIC_HOSTED_CLIENT_ID"] = clientId };

        // Act
        (int exitCode, string error, string output) = await ServerProcess.FailedStartAsync("index", Sut, settings);

        // Assert
        await Assert.That((exitCode, output)).IsEqualTo((1, ""));
        await Assert.That(error).StartsWith("MOD003:", StringComparison.Ordinal);
    }

    /// <summary>
    /// The operator's workspace limit names local workspaces, and a host serves its own, so the published program does
    /// not start in connected mode while the limit is set, also to an empty value.
    /// </summary>
    [Test]
    [EpicRequirement("REQ-C24")]
    [EpicRequirement("backlog-launch")]
    [Arguments("index", "20000000-0000-0000-0000-0000000000a1")]
    [Arguments("index", "")]
    [Arguments("backlog", "20000000-0000-0000-0000-0000000000a1")]
    [Arguments("backlog", "")]
    [Arguments("reviews", "20000000-0000-0000-0000-0000000000a1")]
    [Arguments("reviews", "")]
    public async Task Start_ConnectedWhileTheWorkspaceLimitIsSet_ExitsBeforeProtocolOutput(string module, string limit)
    {
        // Arrange
        var settings = new Dictionary<string, string?>
        {
            ["EPIC_HOSTED_URL"] = "https://epic.invalid",
            ["EPIC_HOSTED_CLIENT_ID"] = "client-one",
            ["MCP_ALLOWED_WORKSPACES"] = limit
        };

        // Act
        (int exitCode, string error, string output) = await ServerProcess.FailedStartAsync(module, Sut, settings);

        // Assert
        await Assert.That((exitCode, output)).IsEqualTo((1, ""));
        await Assert.That(error).StartsWith("MOD003:", StringComparison.Ordinal).And.Contains("MCP_ALLOWED_WORKSPACES");
    }

    /// <summary>
    /// The sign-in command is a command of the published program: it serves no client and says what it needs.
    /// </summary>
    [Test, Property("Requirement", "REQ-C10")]
    public async Task SignInCommand_WithoutAHost_SaysHowToNameOneAndServesNoClient()
    {
        // Arrange
        var settings = new Dictionary<string, string?> { ["EPIC_HOSTED_URL"] = null, ["EPIC_HOSTED_CLIENT_ID"] = null };

        // Act
        (int exitCode, string error, string output) = await ServerProcess.FailedStartAsync("index", Sut, settings, ["sign-in"]);

        // Assert
        await Assert.That((exitCode, output)).IsEqualTo((1, ""));
        await Assert.That(error).Contains("Name the host with --host or EPIC_HOSTED_URL.");
    }

    /// <summary>
    /// Connected to a host and not signed in: the published program starts, offers the same module tools, and a tool
    /// of the slice names the command that signs in. The address is one that no machine answers. The test runs the
    /// program with the .NET host, so the command starts with dotnet and the full path of the program's file. The path
    /// and the shell that the message names depend on the folder of the checkout, and <see cref="SignInInstruction"/>
    /// reads the two together.
    /// </summary>
    [Test]
    [EpicRequirement("REQ-C11")]
    [EpicRequirement("backlog-launch")]
    [Arguments("index", "index_catalog")]
    [Arguments("backlog", "backlog_catalog")]
    public async Task Start_ConnectedToAHostAndNotSignedIn_OffersTheToolsAndNamesTheSignInCommand(string module, string tool, CancellationToken cancellationToken)
    {
        // Arrange
        await using ServerProcess standalone = await ServerProcess.StartAsync(module, Sut);
        await using ServerProcess connected = await ServerProcess.StartAsync(module, Sut,
            new() { ["EPIC_HOSTED_URL"] = "https://epic.invalid", ["EPIC_HOSTED_CLIENT_ID"] = "client-one" });

        // Act
        CallToolResult result = await connected.Client.CallToolAsync(tool, cancellationToken: cancellationToken);

        // Assert
        string[] standaloneTools = [.. (await standalone.Client.ListToolsAsync(cancellationToken: cancellationToken)).Select(tool => tool.Name).Order()];
        string[] connectedTools = [.. (await connected.Client.ListToolsAsync(cancellationToken: cancellationToken)).Select(tool => tool.Name).Order()];
        await Assert.That(connectedTools).IsEquivalentTo(standaloneTools);
        string report = string.Join(' ', result.Content.OfType<TextContentBlock>().Select(block => block.Text));
        (string program, string arguments) = SignInInstruction.Read(report) ?? ("", "");
        await Assert.That((Path.IsPathFullyQualified(program), Path.GetFileName(program), File.Exists(program), arguments))
            .IsEqualTo((true, "Epic.Mcp.Host.dll", true, "sign-in --host https://epic.invalid --client-id client-one")).Because(report);
    }

    /// <summary>
    /// Rejects a misspelled allow-list action before the published host serves either transport.
    /// </summary>
    [Test, Property("Requirement", "startup-failures")]
    public async Task Start_UnknownAction_ExitsBeforeProtocolOutput()
    {
        (int exitCode, string error, string output) = await ServerProcess.FailedStartAsync("workspace", Sut,
            new() { ["MCP_ALLOWED_ACTIONS"] = "workspace.reed" });

        await Assert.That(exitCode).IsEqualTo(1);
        await Assert.That(error).StartsWith("MOD023:", StringComparison.Ordinal);
        await Assert.That(output).IsEmpty();
    }

    [Test, Property("Requirement", "startup-failures")]
    [Arguments("typo", "MOD001")]
    [Arguments("reviews,reviews", "MOD002")]
    [Arguments("reviews,,index", "MOD003")]
    public async Task Start_InvalidSelection_ExitsBeforeProtocolOutput(string value, string code)
    {
        // Arrange
        var root = Sut;

        // Act
        (int ExitCode, string Error, string Output) result = await ServerProcess.FailedStartAsync(value, root);

        // Assert
        await Assert.That(result.ExitCode).IsEqualTo(1);
        await Assert.That(result.Error).StartsWith(code + ":", StringComparison.Ordinal);
        await Assert.That(result.Output).IsEmpty();
    }
}

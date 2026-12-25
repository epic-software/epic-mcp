using System.Text.Json.Nodes;
using Epic.Designer.Contracts;
using Epic.Infra.Hosted.Http;
using Epic.Testing;
using ModelContextProtocol.Protocol;

namespace Epic.ContractTests.ConnectedMode;

/// <summary>
/// Reads the lists of workspaces, contexts and scenarios and a flow through the tools of the local server of a PC, as
/// the Designer view does, with a shared host in the test process: each of the four reads the storage that its call names.
/// </summary>
[Property("Boundary", "Contract")]
public sealed class ConnectedDesignerModelReadTests
{
    private const string Requirement = "designer-connected-model-reads";
    private const string WorkspaceList = "designer_workspace_list";
    private const string DomainList = "designer_domain_list";
    private const string ScenarioList = "designer_scenario_list";
    private const string FlowRead = "designer_flow_read";
    private const string NotListed =
        "MOD101: This host does not list its Designer workspaces. Name a workspace of the host by its ID, or update the host.";

    private static readonly Guid s_workspace = ConnectedDesignerHost.Workspace;

    /// <summary>
    /// On a connected PC each of the four tools reads the host with storage connected and this PC with storage local
    /// or without storage, and its result names the storage that answered.
    /// </summary>
    [Test]
    [EpicRequirement(Requirement)]
    [Arguments(WorkspaceList, "connected", "shared")]
    [Arguments(WorkspaceList, "local", "PC")]
    [Arguments(WorkspaceList, null, "PC")]
    [Arguments(DomainList, "connected", "Ordering")]
    [Arguments(DomainList, "local", "Billing")]
    [Arguments(DomainList, null, "Billing")]
    [Arguments(ScenarioList, "connected", "quote-request")]
    [Arguments(ScenarioList, "local", "")]
    [Arguments(ScenarioList, null, "")]
    [Arguments(FlowRead, "connected", "Retained control")]
    [Arguments(FlowRead, "local", "Invoice")]
    [Arguments(FlowRead, null, "Invoice")]
    public async Task Call_OnAConnectedPc_ReadsTheStorageItNamesAndNamesIt(string tool, string? storage, string expected,
        CancellationToken cancellationToken)
    {
        // Arrange
        await using ConnectedDesignerHost host = await ConnectedDesignerHost.StartAsync(cancellationToken);
        ConnectedDesignerModel model = await ConnectedDesignerModel.ArrangeAsync(host, cancellationToken);
        await using ConnectedDesignerPc pc = await ConnectedDesignerPc.StartAsync(host.Transport, cancellationToken);
        string domainId = storage == "connected" ? model.DomainId : await ArrangePcAsync(pc, model.ControlFlowId, cancellationToken);

        // Act
        JsonObject result = ConnectedDesignerPc.Content(await pc.CallAsync(tool, Arguments(tool, domainId, model.ControlFlowId, storage), cancellationToken));

        // Assert
        await Assert.That((Read(tool, result), result["storage"]!.GetValue<string>())).IsEqualTo((expected, storage ?? "local"));
    }

    /// <summary>
    /// A PC on its own answers the four tools from its database as before: the result has no storage.
    /// </summary>
    [Test]
    [EpicRequirement(Requirement)]
    [Arguments(WorkspaceList, "PC")]
    [Arguments(DomainList, "Billing")]
    [Arguments(ScenarioList, "")]
    [Arguments(FlowRead, "Invoice")]
    public async Task Call_OnAStandalonePc_ReadsThisPcAndNamesNoStorage(string tool, string expected, CancellationToken cancellationToken)
    {
        // Arrange
        var flow = new Guid("76000000-0000-0000-0000-000000000001");
        await using ConnectedDesignerPc pc = await ConnectedDesignerPc.StartAsync(null, cancellationToken);
        string domainId = await ArrangePcAsync(pc, flow, cancellationToken);

        // Act
        JsonObject result = ConnectedDesignerPc.Content(await pc.CallAsync(tool, Arguments(tool, domainId, flow, storage: null), cancellationToken));

        // Assert
        await Assert.That((Read(tool, result), result.ContainsKey("storage"))).IsEqualTo((expected, false));
    }

    /// <summary>
    /// A PC on its own has no storage argument on the four tools, so a call that passes one is refused as invalid input
    /// before the tool runs, with the arguments the tool does take.
    /// </summary>
    [Test]
    [EpicRequirement(Requirement)]
    [Arguments(WorkspaceList)]
    [Arguments(DomainList)]
    [Arguments(ScenarioList)]
    [Arguments(FlowRead)]
    public async Task Call_WithStorageOnAStandalonePc_IsRefusedAsInvalidInput(string tool, CancellationToken cancellationToken)
    {
        // Arrange
        var flow = new Guid("76000000-0000-0000-0000-000000000001");
        await using ConnectedDesignerPc pc = await ConnectedDesignerPc.StartAsync(null, cancellationToken);
        string domainId = await ArrangePcAsync(pc, flow, cancellationToken);

        // Act
        CallToolResult result = await pc.CallAsync(tool, Arguments(tool, domainId, flow, "connected"), cancellationToken);

        // Assert
        await Assert.That((ConnectedIndexServer.FailureOf(result).Kind,
                ConnectedIndexServer.MessageOf(result).StartsWith($"Invalid arguments for '{tool}'. 'storage' is not a parameter of this tool", StringComparison.Ordinal),
                result.StructuredContent is null))
            .IsEqualTo(((string?)"Validation", true, true));
    }

    /// <summary>
    /// The host lists the workspaces it serves to the caller at the catalogue route, and no workspace it does not serve.
    /// </summary>
    [Test]
    [EpicRequirement(Requirement)]
    public async Task Catalog_OfAHost_ListsTheWorkspacesItServes(CancellationToken cancellationToken)
    {
        // Arrange
        await using ConnectedDesignerHost host = await ConnectedDesignerHost.StartAsync(cancellationToken);
        using var request = new HttpRequestMessage(HttpMethod.Get, "/api/designer/v1/catalog");

        // Act
        (int Status, string Body) answer = await host.SendAsync(request, cancellationToken);

        // Assert
        await Assert.That(answer).IsEqualTo((200, $$"""{"workspaces":[{"id":"{{s_workspace:D}}","code":"shared","name":"shared"}]}"""));
    }

    /// <summary>
    /// A host that was built before the catalogue route answers 404 and states no catalogue in its contract. The list
    /// of its workspaces fails as unavailable storage with the advice to name a workspace by its ID, and gives no
    /// workspace of the PC.
    /// </summary>
    [Test]
    [EpicRequirement(Requirement)]
    public async Task WorkspaceList_HostWithoutACatalogue_FailsAsUnavailableWithTheAdvice(CancellationToken cancellationToken)
    {
        // Arrange
        ScriptedHost remote = new ScriptedHost().Answer(404).Answer(200, """{"version":1,"evidence":true}""");
        using var transport = new HostTransport(remote, TimeSpan.FromSeconds(10));
        await using ConnectedDesignerPc pc = await ConnectedDesignerPc.StartAsync(transport, cancellationToken);

        // Act
        CallToolResult result = await pc.CallAsync(WorkspaceList, new { storage = "connected" }, cancellationToken);

        // Assert
        await Assert.That((result.IsError, ConnectedIndexServer.FailureOf(result).Kind, ConnectedIndexServer.MessageOf(result), result.StructuredContent is null))
            .IsEqualTo(((bool?)true, (string?)"Unavailable", NotListed, true));
    }

    /// <summary>
    /// A list that names a workspace twice, without an ID or without a name, and a missing route on a host that states
    /// the catalogue, fail as unavailable storage: nothing of such an answer is offered to choose from.
    /// </summary>
    [Test]
    [EpicRequirement(Requirement)]
    [Arguments("twice")]
    [Arguments("no id")]
    [Arguments("no name")]
    [Arguments("no list")]
    [Arguments("stated and missing")]
    public async Task WorkspaceList_AnswerThatCannotBeUsed_FailsAsUnavailable(string answer, CancellationToken cancellationToken)
    {
        // Arrange
        const string Shared = """{"id":"70000000-0000-0000-0000-000000000001","code":"shared","name":"Shared"}""";
        ScriptedHost remote = answer switch
        {
            "twice" => new ScriptedHost().Answer(200, $$"""{"workspaces":[{{Shared}},{{Shared}}]}"""),
            "no id" => new ScriptedHost().Answer(200, """{"workspaces":[{"id":"00000000-0000-0000-0000-000000000000","code":"shared","name":"Shared"}]}"""),
            "no name" => new ScriptedHost().Answer(200, """{"workspaces":[{"id":"70000000-0000-0000-0000-000000000001","code":"shared","name":" "}]}"""),
            "no list" => new ScriptedHost().Answer(200, "{}"),
            _ => new ScriptedHost().Answer(404).Answer(200, """{"version":1,"catalog":true}""")
        };
        using var transport = new HostTransport(remote, TimeSpan.FromSeconds(10));
        await using ConnectedDesignerPc pc = await ConnectedDesignerPc.StartAsync(transport, cancellationToken);

        // Act
        CallToolResult result = await pc.CallAsync(WorkspaceList, new { storage = "connected" }, cancellationToken);

        // Assert
        await Assert.That((result.IsError, ConnectedIndexServer.FailureOf(result).Kind, result.StructuredContent is null,
                ConnectedIndexServer.MessageOf(result).Contains("Shared", StringComparison.Ordinal)))
            .IsEqualTo(((bool?)true, (string?)"Unavailable", true, false));
    }

    // A PC with the domain Billing and in it the flow Invoice, which has the ID of a flow of the host.
    private static async Task<string> ArrangePcAsync(ConnectedDesignerPc pc, Guid flowId, CancellationToken cancellationToken)
    {
        string domainId = (await pc.Definitions.SaveDomainAsync(s_workspace, null, new("Billing", "Bills customers.", null, null, null, "Draft"),
            cancellationToken)).Id;
        _ = await pc.Local<IDesignerProcesses>().SaveFlowAsync(new(s_workspace, domainId, flowId, "Invoice", null, null,
            Steps: [new(new Guid("76000000-0000-0000-0000-000000000002"), "Price", "Retain the price", 0)]), cancellationToken);
        return domainId;
    }

    private static Dictionary<string, object?> Arguments(string tool, string domainId, Guid flowId, string? storage)
    {
        Dictionary<string, object?> arguments = tool switch
        {
            WorkspaceList => [],
            DomainList => new() { ["workspaceId"] = s_workspace },
            ScenarioList => new() { ["workspaceId"] = s_workspace, ["domainId"] = domainId },
            _ => new() { ["workspaceId"] = s_workspace, ["domainId"] = domainId, ["flowId"] = flowId }
        };
        if (storage is not null)
        {
            arguments["storage"] = storage;
        }

        return arguments;
    }

    // What a result names: the workspaces, the contexts, the scenarios or the flow.
    private static string Read(string tool, JsonObject result) => tool switch
    {
        WorkspaceList => Names(result, "workspaces", "name"),
        DomainList => Names(result, "domains", "name"),
        ScenarioList => Names(result, "scenarios", "id"),
        _ => result["flow"]!["name"]!.GetValue<string>()
    };

    private static string Names(JsonObject result, string list, string member) =>
        string.Join(",", result[list]!.AsArray().Select(item => item![member]!.GetValue<string>()));
}

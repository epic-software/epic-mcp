using System.Net.Http.Headers;
using System.Text;
using System.Text.Json.Nodes;
using Epic.Designer.Addresses;
using Epic.Designer.Contracts;
using Epic.Designer.Requests;
using Epic.Infra.Hosted.Http;
using Epic.Modules.Designer.Reading;
using Epic.Testing;
using ModelContextProtocol.Protocol;

namespace Epic.ContractTests.ConnectedMode;

/// <summary>
/// Reads and changes Designer through the tools of the local server of a PC, as a model does, with a shared host in
/// the test process: <c>designer_catalog</c> and <c>designer_read</c> read the storage that a call names, and
/// <c>designer_change</c> writes on the PC.
/// </summary>
[Property("Boundary", "Contract")]
public sealed class ConnectedDesignerStorageTests
{
    private const string Requirement = "designer-connected-storage";
    private const string HostDomain = "Ordering";
    private const string PcDomain = "Billing";

    private static readonly Guid s_workspace = ConnectedDesignerHost.Workspace;

    /// <summary>
    /// The catalogue of the connected storage holds the models of the host, the one of the local storage those of the
    /// PC, and each names the storage that answered.
    /// </summary>
    [Test]
    [EpicRequirement(Requirement)]
    [Arguments("connected", HostDomain)]
    [Arguments("local", PcDomain)]
    public async Task Catalog_NamedStorage_ReturnsTheModelsOfThatStorage(string storage, string expected, CancellationToken cancellationToken)
    {
        // Arrange
        await using ConnectedDesignerHost host = await ConnectedDesignerHost.StartAsync(cancellationToken);
        await using ConnectedDesignerPc pc = await ArrangeBothAsync(host, cancellationToken);

        // Act
        JsonObject catalog = ConnectedDesignerPc.Content(await pc.CallAsync("designer_catalog", new { workspaceId = s_workspace, storage },
            cancellationToken));

        // Assert
        await Assert.That((Names(catalog, "domains"), catalog["storage"]!.GetValue<string>())).IsEqualTo((expected, storage));
    }

    /// <summary>
    /// A read of the list of domains answers the models of the storage that the call names.
    /// </summary>
    [Test]
    [EpicRequirement(Requirement)]
    [Arguments("connected", HostDomain)]
    [Arguments("local", PcDomain)]
    public async Task Read_NamedStorage_ReturnsTheModelsOfThatStorage(string storage, string expected, CancellationToken cancellationToken)
    {
        // Arrange
        await using ConnectedDesignerHost host = await ConnectedDesignerHost.StartAsync(cancellationToken);
        await using ConnectedDesignerPc pc = await ArrangeBothAsync(host, cancellationToken);

        // Act
        JsonObject domains = ConnectedDesignerPc.Content(await pc.CallAsync("designer_read",
            new { address = $"epic://designer/{s_workspace:D}/domains", storage }, cancellationToken));

        // Assert
        await Assert.That((Names(domains, "domains"), domains["storage"]!.GetValue<string>())).IsEqualTo((expected, storage));
    }

    /// <summary>
    /// A read that names no storage reads the installation's own: the host on a connected PC, the database on a PC on
    /// its own.
    /// </summary>
    [Test]
    [EpicRequirement(Requirement)]
    [Arguments(true, HostDomain, "connected")]
    [Arguments(false, PcDomain, "local")]
    public async Task Catalog_NoStorage_ReadsTheStorageOfTheInstallation(bool connected, string expected, string storage,
        CancellationToken cancellationToken)
    {
        // Arrange
        await using ConnectedDesignerHost host = await ConnectedDesignerHost.StartAsync(cancellationToken);
        await using ConnectedDesignerPc pc = await ArrangeBothAsync(host, cancellationToken, connected);

        // Act
        JsonObject catalog = ConnectedDesignerPc.Content(await pc.CallAsync("designer_catalog", new { workspaceId = s_workspace }, cancellationToken));

        // Assert
        await Assert.That((Names(catalog, "domains"), catalog["storage"]!.GetValue<string>())).IsEqualTo((expected, storage));
    }

    /// <summary>
    /// The addresses of a connected catalogue read back from the host: the domain, its scenarios, its flows and a
    /// shared requirement, which the host answers without a trace.
    /// </summary>
    [Test]
    [EpicRequirement(Requirement)]
    public async Task Read_AddressesOfAConnectedCatalog_ReadBackFromTheHost(CancellationToken cancellationToken)
    {
        // Arrange
        await using ConnectedDesignerHost host = await ConnectedDesignerHost.StartAsync(cancellationToken);
        ConnectedDesignerModel model = await ConnectedDesignerModel.ArrangeAsync(host, cancellationToken);
        await using ConnectedDesignerPc pc = await ConnectedDesignerPc.StartAsync(host.Transport, cancellationToken);
        _ = await pc.Definitions.SaveDomainAsync(s_workspace, null, new(PcDomain, "Bills customers.", null, null, null, "Draft"), cancellationToken);
        JsonObject catalog = ConnectedDesignerPc.Content(await pc.CallAsync("designer_catalog",
            new { workspaceId = s_workspace, storage = "connected" }, cancellationToken));
        JsonObject entry = catalog["domains"]!.AsArray().Single()!.AsObject();
        async Task<JsonObject> Read(string address) =>
            ConnectedDesignerPc.Content(await pc.CallAsync("designer_read", new { address, storage = "connected" }, cancellationToken));

        // Act
        JsonObject domain = await Read(entry["address"]!.GetValue<string>());
        JsonObject scenarios = await Read(entry["scenarioList"]!.GetValue<string>());
        JsonObject flows = await Read(entry["flowList"]!.GetValue<string>());
        JsonObject requirements = await Read(catalog["requirementList"]!.GetValue<string>());
        JsonObject requirement = await Read(requirements["requirements"]!.AsArray().Single()!["address"]!.GetValue<string>());

        // Assert
        await Assert.That((domain["domain"]!["id"]!.GetValue<string>(), domain["domain"]!["name"]!.GetValue<string>(),
                Names(scenarios, "scenarios", "id"), flows["flows"]!.AsArray().Count, requirement["requirement"]!["id"]!.GetValue<string>(),
                string.Join(",", new[] { domain, scenarios, flows, requirements, requirement }.Select(read => read["storage"]!.GetValue<string>()))))
            .IsEqualTo((model.DomainId, HostDomain, model.Scenario.Scenario.Id, 1 + model.Scenario.Flows.Length, "REQ-PRICE",
                "connected,connected,connected,connected,connected"));
    }

    /// <summary>
    /// A host that cannot be reached, a sign-in that is required and a host without the Designer API each fail the
    /// read as unavailable storage, as the read tools of Index and Backlog do, and give no data of the PC.
    /// </summary>
    [Test]
    [EpicRequirement(Requirement)]
    [Arguments("down")]
    [Arguments("signed out")]
    [Arguments("no Designer API")]
    public async Task Catalog_HostNotAvailable_FailsAsUnavailableWithoutLocalData(string failure, CancellationToken cancellationToken)
    {
        // Arrange
        ScriptedHost remote = failure switch
        {
            "down" => new ScriptedHost().Fail(new HttpRequestException("The host is down.")).Fail(new HttpRequestException("The host is down.")),
            "signed out" => new ScriptedHost(),
            _ => new ScriptedHost().Answer(404).Answer(404)
        };
        using var transport = new HostTransport(remote, TimeSpan.FromSeconds(10));
        await using ConnectedDesignerPc pc = await ConnectedDesignerPc.StartAsync(transport, cancellationToken,
            failure == "signed out" ? new FixedHostTokens(null) : null);
        _ = await pc.Definitions.SaveDomainAsync(s_workspace, null, new(PcDomain, "Bills customers.", null, null, null, "Draft"), cancellationToken);

        // Act
        CallToolResult result = await pc.CallAsync("designer_catalog", new { workspaceId = s_workspace }, cancellationToken);

        // Assert
        await Assert.That((result.IsError, ConnectedIndexServer.FailureOf(result).Kind, result.StructuredContent is null,
                ConnectedIndexServer.MessageOf(result).Contains(PcDomain, StringComparison.Ordinal)))
            .IsEqualTo(((bool?)true, (string?)"Unavailable", true, false));
    }

    /// <summary>
    /// A PC on its own refuses a read of the connected storage as invalid input, as Backlog and Index refuse it.
    /// </summary>
    [Test]
    [EpicRequirement(Requirement)]
    public async Task Catalog_ConnectedOnAStandalonePc_IsRefusedAsInvalidInput(CancellationToken cancellationToken)
    {
        // Arrange
        await using ConnectedDesignerPc pc = await ConnectedDesignerPc.StartAsync(null, cancellationToken);
        _ = await pc.Definitions.SaveDomainAsync(s_workspace, null, new(PcDomain, "Bills customers.", null, null, null, "Draft"), cancellationToken);

        // Act
        CallToolResult result = await pc.CallAsync("designer_catalog", new { workspaceId = s_workspace, storage = "connected" }, cancellationToken);

        // Assert
        await Assert.That((ConnectedIndexServer.FailureOf(result).Kind, ConnectedIndexServer.MessageOf(result), result.StructuredContent is null))
            .IsEqualTo(((string?)"Validation", DesignerStorages.NotConnected, true));
    }

    /// <summary>
    /// A change on a connected PC is made in the database of the PC, and the host keeps what it had.
    /// </summary>
    [Test]
    [EpicRequirement(Requirement)]
    public async Task Change_OnAConnectedPc_ChangesThePcAndLeavesTheHost(CancellationToken cancellationToken)
    {
        // Arrange
        await using ConnectedDesignerHost host = await ConnectedDesignerHost.StartAsync(cancellationToken);
        await using ConnectedDesignerPc pc = await ArrangeBothAsync(host, cancellationToken);

        // Act
        CallToolResult result = await pc.CallAsync("designer_change", new
        {
            type = SaveDomainRequest.TypeName,
            version = 1,
            requestId = new Guid("74000000-0000-0000-0000-000000000001"),
            target = DesignerAddress.OfWorkspace(s_workspace),
            input = new { name = "Shipping", purpose = "Sends paid orders to customers.", reviewStatus = "Draft" }
        }, cancellationToken);

        // Assert
        await Assert.That((result.IsError is true,
                string.Join(",", (await pc.Definitions.ListDomainsAsync(s_workspace, cancellationToken)).Select(domain => domain.Name).Order(StringComparer.Ordinal)),
                string.Join(",", (await host.Local<IDesignerDefinitions>().ListDomainsAsync(s_workspace, cancellationToken)).Select(domain => domain.Name))))
            .IsEqualTo((false, PcDomain + ",Shipping", HostDomain));
    }

    /// <summary>
    /// A host that composes the module and maps the API runs both doors on the pipeline the module registered: a
    /// request sent through the route of the API and the same request sent through <c>designer_change</c> of the host
    /// are one request, and the second answers what the first made.
    /// </summary>
    [Test]
    [EpicRequirement(Requirement)]
    public async Task Change_SameRequestThroughTheApiAndTheTool_IsARepeat(CancellationToken cancellationToken)
    {
        // Arrange
        await using ConnectedDesignerHost host = await ConnectedDesignerHost.StartAsync(cancellationToken);
        var requestId = new Guid("74000000-0000-0000-0000-000000000002");
        string target = DesignerAddress.OfWorkspace(s_workspace);
        using var request = new HttpRequestMessage(HttpMethod.Post, "/api/designer/v1/requests")
        {
            Content = new StringContent($$"""
                {"type":"{{SaveDomainRequest.TypeName}}","version":1,"requestId":"{{requestId:D}}","target":"{{target}}",
                 "input":{"name":"Billing","purpose":"Bills customers.","reviewStatus":"Draft"},"door":"http"}
                """, Encoding.UTF8, new MediaTypeHeaderValue("application/json"))
        };
        JsonObject first = JsonNode.Parse((await host.SendAsync(request, cancellationToken)).Body)!.AsObject();

        // Act
        CallToolResult result = await host.Tools.CallToolAsync("designer_change", new Dictionary<string, object?>
        {
            ["type"] = SaveDomainRequest.TypeName,
            ["version"] = 1,
            ["requestId"] = requestId,
            ["target"] = target,
            ["input"] = JsonNode.Parse("""{"name":"Billing","purpose":"Bills customers.","reviewStatus":"Draft"}""")
        }, cancellationToken: cancellationToken);

        // Assert
        JsonObject second = JsonNode.Parse(((TextContentBlock)result.Content.Single()).Text)!.AsObject();
        await Assert.That((first["outcome"]!.GetValue<string>(), second["outcome"]!.GetValue<string>(), second["effects"]!.ToJsonString(), host.Rows().Length))
            .IsEqualTo(("applied", "already_applied", first["effects"]!.ToJsonString(), 1));
    }

    // A host with the domain Ordering and a PC with the domain Billing, in the same workspace.
    private static async Task<ConnectedDesignerPc> ArrangeBothAsync(ConnectedDesignerHost host, CancellationToken cancellationToken, bool connected = true)
    {
        _ = await host.Local<IDesignerDefinitions>().SaveDomainAsync(s_workspace, null, new(HostDomain, "Takes customer orders.", null, null, null, "Draft"),
            cancellationToken);
        ConnectedDesignerPc pc = await ConnectedDesignerPc.StartAsync(connected ? host.Transport : null, cancellationToken);
        try
        {
            _ = await pc.Definitions.SaveDomainAsync(s_workspace, null, new(PcDomain, "Bills customers.", null, null, null, "Draft"), cancellationToken);
            return pc;
        }
        catch
        {
            await pc.DisposeAsync();
            throw;
        }
    }

    private static string Names(JsonObject result, string list, string member = "name") =>
        string.Join(",", result[list]!.AsArray().Select(item => item![member]!.GetValue<string>()));
}

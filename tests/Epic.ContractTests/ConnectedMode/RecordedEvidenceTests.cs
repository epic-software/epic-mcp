using System.Text.Json;
using System.Text.Json.Serialization;
using System.Text.RegularExpressions;
using Epic.ContractTests.DesignerRequests;
using Epic.Designer;
using Epic.Designer.Addresses;
using Epic.Designer.Contracts;
using Epic.Designer.Requests;
using Epic.Mcp;
using Epic.Modules.Designer;
using Epic.Modules.Designer.Requests;
using Epic.Requests;
using Epic.Testing;
using Epic.Workspace.Contracts;
using Microsoft.Extensions.DependencyInjection;
using ModelContextProtocol.Protocol;

namespace Epic.ContractTests.ConnectedMode;

/// <summary>
/// What a shared host stores and serves of the evidence and work-item links that PCs record, at its typed requests and
/// routes, without any access to a provider.
/// </summary>
[Property("Boundary", "Contract")]
public sealed class RecordedEvidenceTests
{
    private const string Requirement = "designer-recorded-evidence";
    private const string Commit = "2222222222222222222222222222222222222222";
    private const string Branch = "refs/heads/main";
    private static readonly Guid s_workspace = ConnectedDesignerHost.Workspace;
    private static readonly Guid s_request = new("78000000-0000-0000-0000-000000000001");

    private static readonly JsonSerializerOptions s_input = new(JsonSerializerDefaults.Web)
    {
        DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull
    };

    private static readonly string[] s_types =
    [
        "designer.register_git_source", "designer.record_implementation_update", "designer.redact_implementation_update", "designer.link_scenario_work_item",
        "designer.unlink_scenario_work_item", "designer.link_requirement_work_item", "designer.unlink_requirement_work_item"
    ];

    /// <summary>
    /// A shared host offers the seven types after the others only when its storage keeps evidence, and a PC never.
    /// </summary>
    [Test]
    [EpicRequirement(Requirement)]
    public async Task Catalogue_WithEvidence_AddsSevenTypesOnASharedHostOnly()
    {
        // Act
        string[] plain = [.. DesignerRequestCatalog.Create(InstallationKind.Shared).TypeNames];
        string[] keeping = [.. DesignerRequestCatalog.Create(InstallationKind.Shared, evidence: true).TypeNames];
        string[] pc = [.. DesignerRequestCatalog.Create(InstallationKind.Connected, evidence: true).TypeNames];

        // Assert
        await Assert.That(keeping).IsEquivalentTo([.. plain, .. s_types], CollectionOrdering.Matching);
        await Assert.That(plain.Concat(pc).Intersect(s_types)).IsEmpty();
    }

    /// <summary>
    /// The example of every contract passes the schema of that contract, and no text names a tool that a shared host lacks.
    /// </summary>
    [Test]
    [EpicRequirement(Requirement)]
    public async Task Contracts_OfTheSevenTypes_AcceptTheirExamplesAndNameNoOtherTool()
    {
        // Arrange
        RequestRegistry<DesignerRequestOperations> registry = DesignerRequestCatalog.Create(InstallationKind.Shared, evidence: true);

        // Act
        JsonElement[] contracts = [.. registry.Requests.Where(request => s_types.Contains(request.Type.Name))
            .Select(request => JsonSerializer.Deserialize<JsonElement>(RequestContracts.Contract(request)))];

        // Assert
        await Assert.That(contracts.Length).IsEqualTo(7);
        await Assert.That(contracts.SelectMany(contract => ToolArguments.Validate(contract.GetProperty("input"),
            contract.GetProperty("example").GetProperty("input").EnumerateObject().Select(member => KeyValuePair.Create(member.Name, member.Value)))))
            .IsEmpty();
        await Assert.That(contracts.Select(contract => contract.GetRawText())
            .SelectMany(text => Regex.Matches(text, @"\bdesigner_[a-z_]+\b", RegexOptions.CultureInvariant).Select(match => match.Value)).Distinct()
            .Except(["designer_catalog", "designer_read", "designer_change"])).IsEmpty();
    }

    /// <summary>
    /// The module composes the stored side with every dependency resolved, in a process that has no Git reader, no
    /// provider connection for Designer and no credential, and registers none of them.
    /// </summary>
    [Test]
    [EpicRequirement(Requirement)]
    public async Task Module_OfAHostThatKeepsEvidence_NeedsNoProviderAccess()
    {
        // Arrange
        var services = new ServiceCollection();
        services.AddLogging();
        var module = new DesignerModule(new DesignerKindStorage(NoDatabase.Path, InstallationKind.Shared, DesignerStoragePorts.Evidence));
        services.AddSingleton<IWorkspaceCatalogQueryService>(new PreUpgradeWorkspaceCatalog(NoDatabase.Path));

        // Act
        module.ConfigureServices(services);
        await using ServiceProvider provider = services.BuildServiceProvider(new ServiceProviderOptions { ValidateOnBuild = true, ValidateScopes = true });
        object[] resolved =
        [
            provider.GetRequiredService<IDesignerSourceRecords>(), provider.GetRequiredService<IDesignerEvidenceRecords>(),
            provider.GetRequiredService<IDesignerWorkItemRecords>(), provider.GetRequiredService<IDesignerTraces>()
        ];

        // Assert
        Type[] access =
        [
            typeof(IHostedGitSourceReader), typeof(HostedSourceAccess), typeof(WorkItemMetadata), typeof(InspectionPreviews), typeof(IHostActor),
            typeof(IDesignerSources), typeof(IDesignerEvidence), typeof(IDesignerWorkItems), typeof(IWorkspaceProviderConnections),
            typeof(IWorkspaceHostedRepositories)
        ];
        await Assert.That(resolved.Length).IsEqualTo(4);
        await Assert.That(services.Select(service => service.ServiceType).Intersect(access)).IsEmpty();
    }

    /// <summary>
    /// The contract route states the evidence only when the host keeps it, next to the catalogue that every host of this build has.
    /// </summary>
    [Test]
    [EpicRequirement(Requirement)]
    [Arguments(true, """{"version":1,"evidence":true,"catalog":true}""", 200)]
    [Arguments(false, """{"version":1,"catalog":true}""", 404)]
    public async Task Contract_StatesTheEvidenceOnlyWhenItIsKept(bool evidence, string expected, int sources, CancellationToken cancellationToken)
    {
        // Arrange
        await using ConnectedDesignerHost host = await ConnectedDesignerHost.StartAsync(cancellationToken, evidence: evidence);

        // Act
        (int _, string body) = await host.SendAsync(new HttpRequestMessage(HttpMethod.Get, "/api/designer/v1/contract"), cancellationToken);
        (int status, string _) = await host.SendAsync(
            new HttpRequestMessage(HttpMethod.Get, $"/api/designer/v1/workspaces/{s_workspace:D}/sources"), cancellationToken);

        // Assert
        await Assert.That((body, status)).IsEqualTo((expected, sources));
    }

    /// <summary>
    /// Registrations of one repository make one source, whatever the spelling of the service, and the last labels win.
    /// </summary>
    [Test]
    [EpicRequirement(Requirement)]
    public async Task RegisterSource_FromTwoPcs_MakesOneSourceWithTheLastLabels(CancellationToken cancellationToken)
    {
        // Arrange
        await using ConnectedDesignerHost host = await ConnectedDesignerHost.StartAsync(cancellationToken, evidence: true);
        var first = new RegisterGitSourceInput("GitHub", "https://github.com/", "https://github.com/energy", "42", "energy/pricing", "pricing");

        // Act
        JsonElement one = await SendAsync(host, RegisterGitSourceRequest.TypeName, Workspace(), first, Guid.NewGuid(), cancellationToken);
        JsonElement two = await SendAsync(host, RegisterGitSourceRequest.TypeName, Workspace(),
            first with { ServiceUrl = "https://GitHub.com", RepositoryLocator = "energy/quotes", RepositoryName = "quotes" }, Guid.NewGuid(), cancellationToken);

        // Assert
        GitSourceDetail source = (await host.Local<IDesignerSourceRecords>().ListAsync(s_workspace, 0, cancellationToken)).Sources.Single();
        string address = DesignerAddress.OfSource(s_workspace, source.Id);
        await Assert.That((EffectOf(one), EffectOf(two), source.Provider, source.RepositoryName, source.ServiceUrl, source.RecordedAtUtc, source.RecordedBy))
            .IsEqualTo((("registered", address), ("registered", address), "github", "quotes", new Uri("https://github.com/"),
                ConnectedDesignerHost.Now, ConnectedDesignerHost.Subject));
    }

    /// <summary>
    /// An excerpt that was left out reads as null at every reader, and an empty selection as empty text.
    /// </summary>
    [Test]
    [EpicRequirement(Requirement)]
    [Arguments(null)]
    [Arguments("")]
    [Arguments("  quote;\r\n")]
    public async Task RecordUpdate_Excerpt_ReadsBackAsItWasSent(string? excerpt, CancellationToken cancellationToken)
    {
        // Arrange
        await using ConnectedDesignerHost host = await ConnectedDesignerHost.StartAsync(cancellationToken, evidence: true);
        Recording recording = await ArrangeAsync(host, cancellationToken);

        // Act
        JsonElement receipt = await SendAsync(host, RecordImplementationUpdateRequest.TypeName, recording.Scenario, recording.Input(excerpt), s_request,
            cancellationToken);

        // Assert
        (int _, string body) = await host.SendAsync(
            new HttpRequestMessage(HttpMethod.Get, $"/api/designer/v1/workspaces/{s_workspace:D}/updates/{s_request:D}"), cancellationToken);
        JsonElement read = JsonSerializer.Deserialize<JsonElement>(body);
        JsonElement stored = read.GetProperty("locations")[0].GetProperty("excerpt");
        await Assert.That((EffectOf(receipt), stored.ValueKind == JsonValueKind.Null ? null : stored.GetString(),
                read.GetProperty("update").GetProperty("recordedBy").GetString()))
            .IsEqualTo((("created", DesignerAddress.OfUpdate(s_workspace, s_request)), excerpt, ConnectedDesignerHost.Subject));
        CallToolResult byAddress = await host.Tools.CallToolAsync("designer_read",
            new Dictionary<string, object?> { ["address"] = DesignerAddress.OfUpdate(s_workspace, s_request) }, cancellationToken: cancellationToken);
        await Assert.That((byAddress.IsError is true, byAddress.StructuredContent!.Value.GetProperty("update").GetProperty("id").GetGuid()))
            .IsEqualTo((false, s_request));
    }

    /// <summary>
    /// The host refuses an update that carries a preview ID or an author, that names a step outside the scenario, a stale
    /// wording or an earlier latest update, and stores nothing.
    /// </summary>
    [Test]
    [EpicRequirement(Requirement)]
    [Arguments("previewId", "invalid_input")]
    [Arguments("author", "invalid_input")]
    [Arguments("scannedAt", "invalid_input")]
    [Arguments("otherStep", "not_found")]
    [Arguments("staleWording", "head_changed")]
    [Arguments("staleLatest", "head_changed")]
    public async Task RecordUpdate_ThatCannotBeTrusted_IsRefused(string fault, string code, CancellationToken cancellationToken)
    {
        // Arrange
        await using ConnectedDesignerHost host = await ConnectedDesignerHost.StartAsync(cancellationToken, evidence: true);
        Recording recording = await ArrangeAsync(host, cancellationToken);
        RecordImplementationUpdateInput valid = recording.Input(null);
        object input = fault switch
        {
            "previewId" => With(valid, "previewId", Guid.NewGuid().ToString("D")),
            "author" => With(valid, "recordedBy", "somebody else"),
            "scannedAt" => valid with { ScannedAtUtc = "yesterday" },
            "otherStep" => valid with { StepId = "71000000-0000-0000-0000-000000000002" },
            "staleWording" => valid with { ExpectedRequirementVersion = new string('0', 64) },
            _ => valid with { ExpectedLatestUpdateId = Guid.NewGuid().ToString("D") }
        };

        // Act
        JsonElement receipt = await SendAsync(host, RecordImplementationUpdateRequest.TypeName, recording.Scenario, input, s_request, cancellationToken);

        // Assert
        await Assert.That((receipt.GetProperty("outcome").GetString(), receipt.GetProperty("code").GetString())).IsEqualTo(("rejected", code));
        await Assert.That(() => host.Local<IDesignerEvidenceRecords>().ReadUpdateAsync(s_workspace, s_request, cancellationToken))
            .ThrowsExactly<DesignerNotFoundException>();
    }

    /// <summary>
    /// Linking the same item twice keeps one link with the last title; unlinking twice removes it once and says so.
    /// </summary>
    [Test]
    [EpicRequirement(Requirement)]
    public async Task WorkItem_LinkAndUnlinkTwice_StateAnEndState(CancellationToken cancellationToken)
    {
        // Arrange
        await using ConnectedDesignerHost host = await ConnectedDesignerHost.StartAsync(cancellationToken, evidence: true);
        Recording recording = await ArrangeAsync(host, cancellationToken);
        var item = new WorkItemInput("AzureDevOps", "https://dev.azure.com/northwind", "7", "#7", "First title",
            "https://dev.azure.com/northwind/Sales/_workitems/edit/7", "northwind");

        // Act
        JsonElement first = await SendAsync(host, LinkScenarioWorkItemRequest.TypeName, recording.Scenario, item, Guid.NewGuid(), cancellationToken);
        _ = await SendAsync(host, LinkScenarioWorkItemRequest.TypeName, recording.Scenario, item with { Title = "Second title" }, Guid.NewGuid(),
            cancellationToken);
        WorkItemLinkDetail linked = (await host.Remote<IDesignerWorkItemRecords>()
            .ReadScenarioAsync(s_workspace, recording.DomainId, recording.ScenarioId, cancellationToken)).References.Single();
        var unlink = new UnlinkWorkItemInput(linked.ReferenceId.ToString("D"));
        JsonElement removed = await SendAsync(host, UnlinkScenarioWorkItemRequest.TypeName, recording.Scenario, unlink, Guid.NewGuid(), cancellationToken);
        JsonElement again = await SendAsync(host, UnlinkScenarioWorkItemRequest.TypeName, recording.Scenario, unlink, Guid.NewGuid(), cancellationToken);

        // Assert
        await Assert.That((first.GetProperty("effects")[0].GetProperty("name").GetString(), linked.Item!.Title, linked.Recorded))
            .IsEqualTo((linked.ReferenceId.ToString("D"), "Second title",
                new RecordedWorkItem("AzureDevOps", new Uri("https://dev.azure.com/northwind"), ConnectedDesignerHost.Now,
                    ConnectedDesignerHost.Subject)));
        await Assert.That((EffectOf(removed).Kind, again.GetProperty("outcome").GetString(),
                again.GetProperty("difference").GetString()!.StartsWith("Nothing changed", StringComparison.Ordinal)))
            .IsEqualTo(("unlinked", "applied", true));
    }

    /// <summary>
    /// An address of a work item that does not lie below the service it names is refused, so a reader never gets a link
    /// that leads elsewhere.
    /// </summary>
    [Test]
    [EpicRequirement(Requirement)]
    [Arguments("https://example.com/northwind/7")]
    [Arguments("https://dev.azure.com/northwinds/7")]
    [Arguments("http://dev.azure.com/northwind/7")]
    [Arguments("https://user:word@dev.azure.com/northwind/7")]
    public async Task LinkWorkItem_AddressOutsideTheService_IsRefused(string url, CancellationToken cancellationToken)
    {
        // Arrange
        await using ConnectedDesignerHost host = await ConnectedDesignerHost.StartAsync(cancellationToken, evidence: true);
        Recording recording = await ArrangeAsync(host, cancellationToken);

        // Act
        JsonElement receipt = await SendAsync(host, LinkScenarioWorkItemRequest.TypeName, recording.Scenario,
            new WorkItemInput("AzureDevOps", "https://dev.azure.com/northwind", "7", "#7", "Title", url, "northwind"), s_request, cancellationToken);

        // Assert
        await Assert.That((receipt.GetProperty("outcome").GetString(), receipt.GetProperty("code").GetString())).IsEqualTo(("rejected", "rule_violated"));
    }

    /// <summary>
    /// The history and the requirement trace of the host answer through the routes what the host's own services answer.
    /// </summary>
    [Test]
    [EpicRequirement(Requirement)]
    public async Task Reads_OverTheRoutes_AnswerWhatTheHostRecorded(CancellationToken cancellationToken)
    {
        // Arrange
        await using ConnectedDesignerHost host = await ConnectedDesignerHost.StartAsync(cancellationToken, evidence: true);
        Recording recording = await ArrangeAsync(host, cancellationToken);
        _ = await SendAsync(host, RecordImplementationUpdateRequest.TypeName, recording.Scenario, recording.Input(null), s_request, cancellationToken);

        // Act
        string[] remote = await ReadAsync(host.Remote<IDesignerSourceRecords>(), host.Remote<IDesignerEvidenceRecords>(), host.Remote<IDesignerTraces>());
        string[] local = await ReadAsync(host.Local<IDesignerSourceRecords>(), host.Local<IDesignerEvidenceRecords>(), host.Local<IDesignerTraces>());

        // Assert
        await Assert.That(remote).IsEquivalentTo(local, CollectionOrdering.Matching);
        await Assert.That(local.All(read => read.Contains(recording.SourceId.ToString("D"), StringComparison.Ordinal))).IsTrue();

        async Task<string[]> ReadAsync(IDesignerSourceRecords sources, IDesignerEvidenceRecords evidence, IDesignerTraces traces) =>
        [
            ConnectedDesignerModel.Json(await sources.ReadAsync(s_workspace, recording.SourceId, Branch, cancellationToken)),
            ConnectedDesignerModel.Json(await evidence.ReadHistoryAsync(s_workspace, recording.StepId, "REQ-PRICE", recording.SourceId, Branch, null, cancellationToken)),
            ConnectedDesignerModel.Json(await traces.ReadScenarioTraceAsync(s_workspace, recording.DomainId, recording.ScenarioId, cancellationToken)),
            ConnectedDesignerModel.Json(await traces.ReadRequirementAsync(s_workspace, "REQ-PRICE", cancellationToken))
        ];
    }

    internal static string Workspace() => DesignerAddress.OfWorkspace(s_workspace);

    internal static (string Kind, string Address) EffectOf(JsonElement receipt) =>
        (receipt.GetProperty("effects")[0].GetProperty("kind").GetString()!, receipt.GetProperty("effects")[0].GetProperty("address").GetString()!);

    private static Dictionary<string, object?> With(RecordImplementationUpdateInput input, string name, string value)
    {
        var members = JsonSerializer.SerializeToElement(input, s_input).EnumerateObject().ToDictionary(member => member.Name, member => (object?)member.Value);
        members[name] = value;
        return members;
    }

    internal static Task<JsonElement> SendAsync(ConnectedDesignerHost host, string type, string target, object input, Guid requestId,
        CancellationToken cancellationToken) =>
        host.Api.SendAsync(new(type, 1, requestId, target, null, JsonSerializer.SerializeToElement(input, input.GetType(), s_input)), cancellationToken);

    internal static async Task<Recording> ArrangeAsync(ConnectedDesignerHost host, CancellationToken cancellationToken)
    {
        ConnectedDesignerModel model = await ConnectedDesignerModel.ArrangeAsync(host, cancellationToken);
        ScenarioTrace trace = await host.Local<IDesignerTraces>()
            .ReadScenarioTraceAsync(s_workspace, model.DomainId, model.Scenario.Scenario.Id, cancellationToken);
        StepRequirementDetail link = trace.Requirements.Single();
        GitSourceDetail source = await host.Local<IDesignerSourceRecords>().RegisterAsync(s_workspace,
            new("GitHub", new Uri("https://github.com/"), "https://github.com/energy", "42", "energy/pricing", "pricing"), ConnectedDesignerHost.Subject,
            cancellationToken);
        return new(model.DomainId, trace.Scenario.Id, link.StepId, source.Id, link.Requirement.DescriptionVersion,
            trace.Steps.Single(step => step.Id == link.StepId).DescriptionVersion);
    }

    internal sealed record Recording(string DomainId, string ScenarioId, Guid StepId, Guid SourceId, string RequirementVersion, string StepVersion)
    {
        internal string Scenario => DesignerAddress.OfScenario(s_workspace, DomainId, ScenarioId);

        internal RecordImplementationUpdateInput Input(string? excerpt) => new(StepId.ToString("D"), "REQ-PRICE", SourceId.ToString("D"), Branch, Commit,
            "2026-12-16T07:59:00Z", RequirementVersion, StepVersion, ImplementationAssessment.Implemented, "The price is kept.",
            [new("src/Quote.cs", 3, 4, "Stores the quote.", Commit, Excerpt: excerpt)]);
    }
}

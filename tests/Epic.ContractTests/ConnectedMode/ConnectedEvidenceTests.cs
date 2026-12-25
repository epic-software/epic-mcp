using System.Text.Json;
using System.Text.Json.Nodes;
using Epic.Designer.Addresses;
using Epic.Designer.Contracts;
using Epic.Designer.Data.Remote.Hosting;
using Epic.Designer.Requests;
using Epic.Infra.Hosted.Http;
using Epic.Modules.Designer.Composition;
using Epic.Requests;
using Epic.Testing;
using Microsoft.Extensions.DependencyInjection;
using ModelContextProtocol.Protocol;

namespace Epic.ContractTests.ConnectedMode;

/// <summary>
/// The evidence and work-item tools of a PC that is connected to a host: the PC reads the provider, the host keeps the
/// record, and the results say where it is.
/// </summary>
[Property("Boundary", "Contract")]
public sealed class ConnectedEvidenceTests
{
    private const string Requirement = "designer-connected-evidence";
    private const string Service = "https://dev.azure.com/northwind";
    private static readonly Guid s_workspace = ConnectedDesignerHost.Workspace;

    private static readonly string[] s_choosing =
    [
        "designer_git_source_register", "designer_git_source_list", "designer_git_source_inspect", "designer_git_code_inspect",
        "designer_implementation_update_record", "designer_implementation_update_read", "designer_implementation_history", "designer_scenario_trace",
        "designer_requirement_read", "designer_scenario_work_item_list", "designer_scenario_work_item_link", "designer_scenario_work_item_unlink",
        "designer_requirement_work_item_link", "designer_requirement_work_item_unlink"
    ];

    /// <summary>
    /// A recording without includeSource reaches the host without the text of the code, by the person the host signed in,
    /// and leaves nothing on the PC.
    /// </summary>
    [Test]
    [EpicRequirement(Requirement)]
    public async Task Record_WithoutIncludeSource_KeepsTheTextOnThePc(CancellationToken cancellationToken)
    {
        // Arrange
        await using EvidenceArrangement app = await EvidenceArrangement.StartAsync(cancellationToken);
        JsonObject source = await app.RegisterSourceAsync(cancellationToken);

        // Act
        JsonObject recorded = ConnectedDesignerPc.Content(
            await app.RecordAsync(app.Assessment(source["id"]!.GetValue<Guid>()), includeSource: null, cancellationToken));

        // Assert
        ImplementationUpdateDetail stored = await app.Host.Local<IDesignerEvidenceRecords>()
            .ReadUpdateAsync(s_workspace, EvidenceArrangement.UpdateId, cancellationToken);
        CodeLocationDetail location = stored.Locations.Single();
        await Assert.That((location.RelativePath, location.StartLine, location.EndLine, location.Explanation, location.Excerpt))
            .IsEqualTo(("src/Quote.cs", 3, 4, "Stores the quote.", null));
        await Assert.That((stored.Update.RecordedBy, stored.Update.Sequence, recorded["storage"]!.GetValue<string>(),
                recorded["locations"]![0]!.AsObject().ContainsKey("excerpt"), recorded["locations"]![0]!["excerpt"] is null))
            .IsEqualTo((ConnectedDesignerHost.Subject, 1, "connected", true, true));
        await Assert.That(recorded.ToJsonString()).DoesNotContain("Build()", StringComparison.Ordinal);
        await Assert.That((await app.Pc.Local<IDesignerSources>().ListSourcesAsync(s_workspace, cancellationToken)).Sources).IsEmpty();
    }

    /// <summary>
    /// A recording with includeSource stores the exact text.
    /// </summary>
    [Test]
    [EpicRequirement(Requirement)]
    public async Task Record_WithIncludeSource_StoresTheExactText(CancellationToken cancellationToken)
    {
        // Arrange
        await using EvidenceArrangement app = await EvidenceArrangement.StartAsync(cancellationToken);
        JsonObject source = await app.RegisterSourceAsync(cancellationToken);

        // Act
        _ = ConnectedDesignerPc.Content(await app.RecordAsync(app.Assessment(source["id"]!.GetValue<Guid>()), includeSource: true, cancellationToken));

        // Assert
        ImplementationUpdateDetail stored = await app.Host.Local<IDesignerEvidenceRecords>()
            .ReadUpdateAsync(s_workspace, EvidenceArrangement.UpdateId, cancellationToken);
        await Assert.That(stored.Locations.Single().Excerpt).IsEqualTo(EvidenceArrangement.SourceText);
    }

    /// <summary>
    /// The same recording again answers the recorded update without reading the code again.
    /// </summary>
    [Test]
    [EpicRequirement(Requirement)]
    public async Task Record_SameUpdateAgain_AnswersTheRecordedUpdate(CancellationToken cancellationToken)
    {
        // Arrange
        await using EvidenceArrangement app = await EvidenceArrangement.StartAsync(cancellationToken);
        RecordImplementationUpdate assessment = app.Assessment((await app.RegisterSourceAsync(cancellationToken))["id"]!.GetValue<Guid>());
        JsonObject first = ConnectedDesignerPc.Content(await app.RecordAsync(assessment, false, cancellationToken));

        // Act
        JsonObject second = ConnectedDesignerPc.Content(await app.RecordAsync(assessment, false, cancellationToken));

        // Assert
        await Assert.That((second.ToJsonString(), app.Git.Captures,
                app.Host.Rows().Count(row => row.Type == RecordImplementationUpdateRequest.TypeName)))
            .IsEqualTo((first.ToJsonString(), 1, 1));
    }

    /// <summary>
    /// The same update ID with other content, or with the text included where it was left out, is a conflict.
    /// </summary>
    [Test]
    [EpicRequirement(Requirement)]
    [Arguments(true, "The price is kept.")]
    [Arguments(false, "The price is lost.")]
    public async Task Record_SameIdOtherContent_IsAConflict(bool includeSource, string summary, CancellationToken cancellationToken)
    {
        // Arrange
        await using EvidenceArrangement app = await EvidenceArrangement.StartAsync(cancellationToken);
        RecordImplementationUpdate assessment = app.Assessment((await app.RegisterSourceAsync(cancellationToken))["id"]!.GetValue<Guid>());
        _ = ConnectedDesignerPc.Content(await app.RecordAsync(assessment, false, cancellationToken));

        // Act
        CallToolResult actual = await app.RecordAsync(assessment with { Summary = summary }, includeSource, cancellationToken);

        // Assert
        await Assert.That((actual.IsError, ConnectedIndexServer.MessageOf(actual).Contains("different request", StringComparison.Ordinal)))
            .IsEqualTo((true, true));
    }

    /// <summary>
    /// A preview made on the PC is reused for a recording on the host, and the host gets no preview ID.
    /// </summary>
    [Test]
    [EpicRequirement(Requirement)]
    public async Task Record_AfterAPreview_ReusesWhatThePcRead(CancellationToken cancellationToken)
    {
        // Arrange
        await using EvidenceArrangement app = await EvidenceArrangement.StartAsync(cancellationToken);
        Guid source = (await app.RegisterSourceAsync(cancellationToken))["id"]!.GetValue<Guid>();
        JsonObject preview = ConnectedDesignerPc.Content(await app.Pc.CallAsync("designer_git_code_inspect", new
        {
            request = new InspectGitCode(s_workspace, source, EvidenceArrangement.Branch, EvidenceArrangement.Head, [new("src/Quote.cs", 3, 4)]),
            storage = "connected"
        }, cancellationToken));

        // Act
        CallToolResult actual = await app.RecordAsync(app.Assessment(source) with { PreviewId = preview["previewId"]!.GetValue<Guid>() }, true,
            cancellationToken);

        // Assert
        await Assert.That((ConnectedDesignerPc.Content(actual)["locations"]![0]!["excerpt"]!.GetValue<string>(), app.Git.Captures))
            .IsEqualTo((EvidenceArrangement.SourceText, 1));
    }

    /// <summary>
    /// A PC without a provider connection to the service of a source of the host is told to register it.
    /// </summary>
    [Test]
    [EpicRequirement(Requirement)]
    public async Task Inspect_SourceOfAServiceThisPcDoesNotKnow_AsksToRegisterIt(CancellationToken cancellationToken)
    {
        // Arrange
        await using EvidenceArrangement app = await EvidenceArrangement.StartAsync(cancellationToken);
        GitSourceDetail source = await app.Host.Local<IDesignerSourceRecords>().RegisterAsync(s_workspace,
            new("GitHub", new Uri("https://github.com/"), "https://github.com/energy", "42", "energy/pricing", "pricing"), "person-two", cancellationToken);

        // Act
        CallToolResult actual = await app.Pc.CallAsync("designer_git_source_inspect",
            new { workspaceId = s_workspace, sourceId = source.Id, refName = EvidenceArrangement.Branch, storage = "connected" }, cancellationToken);

        // Assert
        await Assert.That((actual.IsError, ConnectedIndexServer.MessageOf(actual).Contains("Register it on this PC first", StringComparison.Ordinal)))
            .IsEqualTo((true, true));
    }

    /// <summary>
    /// The traces of the host show the assessment and the work items as recorded, also after the title changed at the provider.
    /// </summary>
    [Test]
    [EpicRequirement(Requirement)]
    public async Task Trace_OfTheHost_ShowsWhatWasRecorded(CancellationToken cancellationToken)
    {
        // Arrange
        await using EvidenceArrangement app = await EvidenceArrangement.StartAsync(cancellationToken);
        Guid source = (await app.RegisterSourceAsync(cancellationToken))["id"]!.GetValue<Guid>();
        _ = ConnectedDesignerPc.Content(await app.RecordAsync(app.Assessment(source), false, cancellationToken));
        Guid boards = await app.RegisterProviderAsync("AzureDevOps", Service, cancellationToken);
        JsonObject linked = ConnectedDesignerPc.Content(await app.Pc.CallAsync("designer_requirement_work_item_link",
            new { workspaceId = s_workspace, requirementId = "REQ-PRICE", providerConnectionId = boards, locator = "7", storage = "connected" },
            cancellationToken));
        app.Boards.Title = "Renamed at the provider";

        // Act
        JsonObject trace = ConnectedDesignerPc.Content(await app.Pc.CallAsync("designer_scenario_trace",
            new { workspaceId = s_workspace, domainId = app.Model.DomainId, scenarioId = app.ScenarioId, storage = "connected" }, cancellationToken));

        // Assert
        JsonObject item = trace["requirementWorkItems"]!["REQ-PRICE"]![0]!.AsObject();
        await Assert.That((trace["storage"]!.GetValue<string>(), linked["storage"]!.GetValue<string>(), item["item"]!["title"]!.GetValue<string>(),
                item["recorded"]!["provider"]!.GetValue<string>(), item["recorded"]!["serviceUrl"]!.GetValue<string>()))
            .IsEqualTo(("connected", "connected", "Original board title", "AzureDevOps", Service));
        await Assert.That(trace["requirements"]!.AsArray().SelectMany(link => link!["latestUpdates"]!.AsArray())
            .Select(update => update!["id"]!.GetValue<Guid>())).IsEquivalentTo([EvidenceArrangement.UpdateId]);
    }

    /// <summary>
    /// A scenario link is made on the host, listed as recorded and removed. Removing it again succeeds and changes nothing.
    /// </summary>
    [Test]
    [EpicRequirement(Requirement)]
    public async Task ScenarioWorkItem_LinkListAndUnlink_WorkOnTheHost(CancellationToken cancellationToken)
    {
        // Arrange
        await using EvidenceArrangement app = await EvidenceArrangement.StartAsync(cancellationToken);
        Guid boards = await app.RegisterProviderAsync("AzureDevOps", Service, cancellationToken);
        var scenario = new { workspaceId = s_workspace, domainId = app.Model.DomainId, scenarioId = app.ScenarioId, storage = "connected" };

        // Act
        JsonObject linked = ConnectedDesignerPc.Content(await app.Pc.CallAsync("designer_scenario_work_item_link",
            new { scenario.workspaceId, scenario.domainId, scenario.scenarioId, providerConnectionId = boards, locator = "7", scenario.storage },
            cancellationToken));
        JsonObject listed = ConnectedDesignerPc.Content(await app.Pc.CallAsync("designer_scenario_work_item_list", scenario, cancellationToken));
        Guid reference = linked["referenceId"]!.GetValue<Guid>();
        object unlink = new { scenario.workspaceId, scenario.domainId, scenario.scenarioId, referenceId = reference, scenario.storage };
        JsonObject first = ConnectedDesignerPc.Content(await app.Pc.CallAsync("designer_scenario_work_item_unlink", unlink, cancellationToken));
        JsonObject second = ConnectedDesignerPc.Content(await app.Pc.CallAsync("designer_scenario_work_item_unlink", unlink, cancellationToken));

        // Assert
        await Assert.That((listed["references"]!.AsArray().Single()!["referenceId"]!.GetValue<Guid>(), first["storage"]!.GetValue<string>(),
                second["storage"]!.GetValue<string>())).IsEqualTo((reference, "connected", "connected"));
        await Assert.That((await app.Host.Local<IDesignerWorkItemRecords>()
            .ReadScenarioAsync(s_workspace, app.Model.DomainId, app.ScenarioId, cancellationToken)).References).IsEmpty();
        await Assert.That((await app.Pc.Local<IDesignerRequirements>().ListRequirementsAsync(s_workspace, cancellationToken))).IsEmpty();
    }

    /// <summary>
    /// A host whose storage keeps no evidence is reported as such, and no request to record reaches it.
    /// </summary>
    [Test]
    [EpicRequirement(Requirement)]
    public async Task ListSources_HostThatKeepsNoEvidence_SaysSo(CancellationToken cancellationToken)
    {
        // Arrange
        await using EvidenceArrangement app = await EvidenceArrangement.StartAsync(cancellationToken, evidence: false);

        // Act
        CallToolResult actual = await app.Pc.CallAsync("designer_git_source_list", new { workspaceId = s_workspace, storage = "connected" },
            cancellationToken);

        // Assert
        await Assert.That((actual.IsError, ConnectedIndexServer.MessageOf(actual).Contains(DesignerHost.EvidenceNotOffered, StringComparison.Ordinal)))
            .IsEqualTo((true, true));
    }

    /// <summary>
    /// A call that names no storage works on this PC and says so.
    /// </summary>
    [Test]
    [EpicRequirement(Requirement)]
    public async Task ListSources_WithoutStorage_ReadsThisPc(CancellationToken cancellationToken)
    {
        // Arrange
        await using EvidenceArrangement app = await EvidenceArrangement.StartAsync(cancellationToken);
        _ = await app.RegisterSourceAsync(cancellationToken);

        // Act
        JsonObject actual = ConnectedDesignerPc.Content(
            await app.Pc.CallAsync("designer_git_source_list", new { workspaceId = s_workspace }, cancellationToken));

        // Assert
        await Assert.That((actual["storage"]!.GetValue<string>(), actual["sources"]!.AsArray().Count)).IsEqualTo(("local", 0));
    }

    /// <summary>
    /// The tools list the arguments for a host, and results that name their storage, only on a connected PC.
    /// </summary>
    [Test]
    [EpicRequirement(Requirement)]
    [Arguments(true)]
    [Arguments(false)]
    public async Task Tools_OfAPc_ListTheArgumentsForAHostOnlyWhenConnected(bool connected, CancellationToken cancellationToken)
    {
        // Act
        IReadOnlyList<Tool> tools = await ToolSurface.ListAsync(LocalDesignerModule.Create(NoDatabase.Path, connected ? ConnectedIndex.Settings : null),
            cancellationToken: cancellationToken);

        // Assert
        Tool[] choosing = [.. tools.Where(tool => s_choosing.Contains(tool.Name))];
        await Assert.That(choosing.Length).IsEqualTo(s_choosing.Length);
        await Assert.That(choosing.Where(tool => Has(tool.InputSchema, "storage") != connected || Has(tool.OutputSchema!.Value, "storage") != connected))
            .IsEmpty();
        JsonElement record = choosing.Single(tool => tool.Name == "designer_implementation_update_record").InputSchema;
        await Assert.That((Has(record, "domainId"), Has(record, "scenarioId"), Has(record, "includeSource"))).IsEqualTo((connected, connected, connected));
    }

    /// <summary>
    /// An answer that does not confirm the request makes the PC send the identical envelope once more, and the answer
    /// to the repeat settles it.
    /// </summary>
    [Test]
    [EpicRequirement(Requirement)]
    public async Task SendPrimitive_UnconfirmedRequest_RepeatsTheSameEnvelope(CancellationToken cancellationToken)
    {
        // Arrange
        var request = new Guid("77000000-0000-0000-0000-000000000009");
        string receipt = $$"""{"outcome":"already_applied","requestId":"{{request:D}}","effects":[{"kind":"registered","address":"a"}]}""";
        ScriptedHost host = new ScriptedHost().Fail(new HttpRequestException("lost")).Answer(200, receipt);
        using var transport = new HostTransport(host, TimeSpan.FromSeconds(10));
        await using ServiceProvider client = ConnectedDesignerHost.Client(transport);

        // Act
        RequestMade made = await client.GetRequiredService<DesignerHostRequests>().SendAsync(UnlinkScenarioWorkItemRequest.TypeName,
            DesignerAddress.OfScenario(s_workspace, "D", "s"), new UnlinkWorkItemInput(request.ToString("D")), cancellationToken, request);

        // Assert
        await Assert.That((made.Effects.Single().Kind, host.Requests.Count, host.Requests[0].Body == host.Requests[1].Body))
            .IsEqualTo(("registered", 2, true));
    }

    /// <summary>
    /// When the repeat does not confirm the request either, the outcome is reported as unknown.
    /// </summary>
    [Test]
    [EpicRequirement(Requirement)]
    public async Task SendPrimitive_RepeatThatIsNotConfirmed_LeavesTheOutcomeUnknown(CancellationToken cancellationToken)
    {
        // Arrange
        ScriptedHost host = new ScriptedHost().Fail(new HttpRequestException("lost")).Fail(new HttpRequestException("lost"));
        using var transport = new HostTransport(host, TimeSpan.FromSeconds(10));
        await using ServiceProvider client = ConnectedDesignerHost.Client(transport);

        // Act
        DesignerStorageException failure = (await Assert.That(() => client.GetRequiredService<DesignerHostRequests>().SendAsync(
            UnlinkScenarioWorkItemRequest.TypeName, DesignerAddress.OfScenario(s_workspace, "D", "s"),
            new UnlinkWorkItemInput(Guid.NewGuid().ToString("D")), cancellationToken)).ThrowsExactly<DesignerStorageException>())!;

        // Assert
        await Assert.That((failure.OutcomeUnknown, host.Requests.Count)).IsEqualTo((true, 2));
    }

    /// <summary>
    /// A refusal of the host becomes the failure that the services of this PC throw for the same fault.
    /// </summary>
    [Test]
    [EpicRequirement(Requirement)]
    [Arguments("invalid_input", nameof(DesignerValidationException))]
    [Arguments("rule_violated", nameof(DesignerValidationException))]
    [Arguments("unknown_type", nameof(DesignerValidationException))]
    [Arguments("not_found", nameof(DesignerNotFoundException))]
    [Arguments("head_changed", nameof(DesignerConflictException))]
    [Arguments("request_id_reused", nameof(DesignerConflictException))]
    [Arguments("not_allowed", nameof(DesignerStorageException))]
    public async Task SendPrimitive_Refusal_BecomesTheFailureOfTheLocalService(string code, string expected, CancellationToken cancellationToken)
    {
        // Arrange
        var request = new Guid("77000000-0000-0000-0000-000000000009");
        ScriptedHost host = new ScriptedHost()
            .Answer(200, $$"""{"outcome":"rejected","requestId":"{{request:D}}","code":"{{code}}","message":"Refused."}""");
        using var transport = new HostTransport(host, TimeSpan.FromSeconds(10));
        await using ServiceProvider client = ConnectedDesignerHost.Client(transport);

        // Act
        Exception failure = (await Assert.That(() => client.GetRequiredService<DesignerHostRequests>().SendAsync(UnlinkScenarioWorkItemRequest.TypeName,
            DesignerAddress.OfScenario(s_workspace, "D", "s"), new UnlinkWorkItemInput(request.ToString("D")), cancellationToken, request))
            .Throws<Exception>())!;

        // Assert
        await Assert.That((failure.GetType().Name, host.Requests.Count)).IsEqualTo((expected, 1));
    }

    private static bool Has(JsonElement schema, string property) => schema.GetProperty("properties").TryGetProperty(property, out _);
}

using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;
using Epic.ContractTests.ConnectedMode;
using Epic.Designer;
using Epic.Designer.Contracts;
using Epic.Infra.Git;
using Epic.Mcp;
using Epic.Modules.Designer;
using Epic.Modules.Designer.Composition;
using Epic.Testing;
using Epic.Workspace;
using Epic.Workspace.Contracts;
using Epic.Workspace.Contracts.WorkItems;
using Microsoft.Extensions.DependencyInjection;
using ModelContextProtocol.Protocol;

namespace Epic.ContractTests;

/// <summary>
/// Holds the envelopes that the shared frontend package publishes for every Designer adapter to the answers of the tools.
/// </summary>
[Property("Boundary", "Contract")]
public sealed partial class DesignerEnvelopeTests
{
    private static DesignerModule Sut => LocalDesignerModule.Create(NoDatabase.Path);

    /// <summary>
    /// The reads of records on a host have the shape of the reads of a PC, with who recorded them and when, and with null for
    /// a source text that the host does not keep.
    /// </summary>
    [Test]
    [EpicRequirement("designer-shared-envelopes")]
    public async Task DesignerTools_ConnectedStorage_ReturnTheRecordedEnvelopesOfTheSharedPackage(CancellationToken cancellationToken)
    {
        // Arrange
        await using EvidenceArrangement app = await EvidenceArrangement.StartAsync(cancellationToken);
        Guid workspace = ConnectedDesignerHost.Workspace;
        Guid source = (await app.RegisterSourceAsync(cancellationToken))["id"]!.GetValue<Guid>();
        RecordImplementationUpdate assessment = app.Assessment(source) with
        {
            Assessment = ImplementationAssessment.Partial,
            Gaps = "The price can still change.",
            Locations = [new("src/Quote.cs", 3, 4, "Stores the quote."), new("src/Price.cs", 1, 2, "Reads the price.")]
        };
        _ = ConnectedDesignerPc.Content(await app.RecordAsync(assessment, includeSource: true, cancellationToken));
        _ = await app.Host.Local<IDesignerEvidenceRecords>().RedactAsync(workspace, EvidenceArrangement.UpdateId, 2, cancellationToken);
        Guid boards = await app.RegisterProviderAsync("AzureDevOps", "https://dev.azure.com/northwind", cancellationToken);
        var scenario = new { workspaceId = workspace, domainId = app.Model.DomainId, scenarioId = app.ScenarioId, storage = "connected" };
        _ = await Call("designer_scenario_work_item_link",
            new { scenario.workspaceId, scenario.domainId, scenario.scenarioId, providerConnectionId = boards, locator = "42", scenario.storage });
        _ = await Call("designer_requirement_work_item_link",
            new { scenario.workspaceId, requirementId = "REQ-PRICE", providerConnectionId = boards, locator = "43", scenario.storage });
        Dictionary<string, string> generated = new(StringComparer.Ordinal);

        // Act and assert
        // The trace lists its steps by the generated ID of their flow, so the order of the answer differs from run to run.
        JsonObject trace = JsonNode.Parse((await Call("designer_scenario_trace", scenario)).GetRawText())!.AsObject();
        trace["steps"] = new JsonArray([.. trace["steps"]!.AsArray().OrderBy(step => step!["label"]!.GetValue<string>(), StringComparer.Ordinal)
            .Select(step => step!.DeepClone())]);
        await Match("trace-recorded", JsonSerializer.SerializeToElement(trace));
        await Match("implementation-recorded",
            await Call("designer_implementation_update_read", new { workspaceId = workspace, updateId = EvidenceArrangement.UpdateId, storage = "connected" }));
        await Match("work-items-recorded", await Call("designer_scenario_work_item_list", scenario));

        async Task<JsonElement> Call(string tool, object arguments) =>
            JsonSerializer.SerializeToElement(ConnectedDesignerPc.Content(await app.Pc.CallAsync(tool, arguments, cancellationToken)));

        // Names every generated ID by its first place in the answers, so the fixtures are the same after every run.
        Task Match(string operation, JsonElement answer)
        {
            foreach (Match id in GeneratedId().Matches(answer.GetRawText()))
            {
                _ = generated.TryAdd(id.Groups["id"].Value, id.Groups["prefix"].Value + $"20000000-0000-0000-0000-{generated.Count + 1:D12}");
            }

            return WebPayload.MatchPackageAsync("designer", operation, answer, generated, cancellationToken);
        }
    }

    [GeneratedRegex("\"(?<id>(?<prefix>[A-Z]+-)?[0-9a-f]{8}(-[0-9a-f]{4}){3}-[0-9a-f]{12})\"", RegexOptions.CultureInvariant | RegexOptions.ExplicitCapture)]
    private static partial Regex GeneratedId();

    [Test]
    [EpicRequirement("designer-shared-envelopes")]
    public async Task DesignerTools_ReturnTheEnvelopesOfTheSharedPackage(CancellationToken cancellationToken)
    {
        // Arrange
        await using WireFixture host = await WireFixture.StartAsync(Sut, configure: services =>
        {
            DesignerTests.GitReader git = new();
            services.AddSingleton<IHostedGitSourceReader>(git);
            services.AddSingleton<IWorkspaceHostedRepositoryResolver>(git);
            services.AddSingleton<IWorkspaceCheckoutOriginReader, GitOriginQueryService>();
            services.AddSingleton<IWorkspaceHostedCheckoutBinding, WorkspaceHostedCheckoutBinding>();
            services.AddSingleton<IWorkspaceWorkItemProvider>(new DesignerTests.BoardProvider());
            services.AddSingleton<IHostActor>(new WirePayloadTests.FixtureAssessmentActor());
        });
        await CatalogSeed.EnsureRepositoryAsync(host.DatabasePath, cancellationToken: cancellationToken);
        Guid workspace = CatalogSeed.Workspace;
        Guid flow = Fixed(31), quote = Fixed(32), price = Fixed(33), child = Fixed(34), credit = Fixed(35), update = Fixed(36);
        const string head = "2222222222222222222222222222222222222222";
        Dictionary<string, string> generated = new(StringComparer.Ordinal);

        // Act and assert
        await Match("workspaces", await Call("designer_workspace_list"));
        string domain = (await Call("designer_domain_save", ("workspaceId", workspace),
            ("input", new DomainInput("Orders", "Accept orders", "Quotes and orders", "Invoices", "Reviewed with Sales", "Draft")))).GetProperty("id").GetString()!;
        generated.Add(domain, "DOM-" + Fixed(41));
        await Match("domains", await Call("designer_domain_list", ("workspaceId", workspace)));

        ScenarioNarrative accept = new("Accept orders", new(["The customer exists."], ["Prices are agreed."]),
            new("Sales", "Order arrives", ["Customer reference"], ["Check the order", "Confirm the quote"]), ["The order is recorded."],
            [new("Unknown customer", "Sales registers the customer.", "Who checks the credit?")], [new("When is an order final?", "The handoff to Delivery")],
            "Order dossier", new("Intake", "Orders", 0, 0, IsGroupOverview: true), "flowchart LR\n  Order --> Quote");
        ScenarioNarrative settle = new("Settle orders", new([], []), new("Finance", "Order is delivered", [], []), [], [], [], "",
            new("Intake", null, 0, 1));
        await Match("save-scenario", await Request("designer_scenario_save", new SaveScenario(workspace, domain, "accept", "Accept", accept, NewProcessFlowId: flow)));
        _ = await Request("designer_scenario_save", new SaveScenario(workspace, domain, "settle", "Settle", settle));
        await Match("reorder-scenarios", await Request("designer_scenario_reorder",
            new ReorderScenarios(workspace, domain, "Intake", [new("settle", 0), new("accept", 0)])));
        await Match("scenarios", await InDomain("designer_scenario_list"));

        _ = await Request("designer_flow_save", new SaveProcessFlow(workspace, domain, flow, "Accept", null, null, ExpectedVersion: 0,
            Steps: [new(quote, "Quote", "Confirm the quote.", 0), new(price, "Price", "Agree a price.", 1)]));
        _ = await Request("designer_flow_save", new SaveProcessFlow(workspace, domain, child, "Check credit", flow, 2, ExpectedParentVersion: 1,
            Steps: [new(credit, "Credit", "Read the credit limit.", 0)]));
        long version = (await InDomain("designer_flow_read", ("flowId", flow))).GetProperty("flow").GetProperty("structureVersion").GetInt64();
        JsonElement process = await Request("designer_flow_save", new SaveProcessFlow(workspace, domain, flow, "Accept", null, null, ExpectedVersion: version,
            Steps: [new(quote, "Quote", "Confirm the quoted price.", 0), new(price, "Price", "Agree a price.", 1, Retire: true)]));
        await Match("save-flow", process);
        await Match("flow", await InDomain("designer_flow_read", ("flowId", flow)));

        Guid board = Generated(await Request("designer_provider_register",
            new RegisterDesignerProvider(workspace, "AzureDevOps", new("https://dev.azure.com/approved"))), "id", 42);
        await Match("work-item-providers", await Call("designer_work_item_provider_list", ("workspaceId", workspace)));
        JsonElement linked = await InScenario("designer_scenario_work_item_link", ("providerConnectionId", board), ("locator", "42"));
        Guid reference = Generated(linked, "referenceId", 43);
        await Match("link-work-item", linked);
        await Match("work-items", await InScenario("designer_scenario_work_item_list"));
        await Match("unlink-work-item", await InScenario("designer_scenario_work_item_unlink", ("referenceId", reference)));

        JsonElement requirement = (await Request("designer_requirement_link",
            new LinkStepRequirement(workspace, quote, "REQ-01", "Preserve the quoted price."))).GetProperty("requirement");
        _ = Generated(await Call("designer_requirement_work_item_link", ("workspaceId", workspace), ("requirementId", "REQ-01"),
            ("providerConnectionId", board), ("locator", "43")), "referenceId", 44);
        Guid provider = Generated(await Request("designer_provider_register",
            new RegisterDesignerProvider(workspace, "github", new("https://github.com"))), "id", 45);
        Guid source = Generated(await Request("designer_git_source_register", new RegisterGitSource(workspace, provider, "energy/pricing")), "id", 46);
        _ = await Request("designer_implementation_update_record", new RecordImplementationUpdate(workspace, quote, "REQ-01", source,
            "refs/heads/main", head, requirement.GetProperty("descriptionVersion").GetString()!,
            process.GetProperty("steps")[0].GetProperty("descriptionVersion").GetString()!, null, update, ImplementationAssessment.Partial,
            "Stores the quote.", "The price can still change.",
            [new("src/Pricing.cs", 1, 2, "Writes the quote."), new("canvas/Quote.msapp", 4, 5, "Shows the quote.", "Src/Quote.pa.yaml")]));
        await Match("implementation", await Call("designer_implementation_update_read", ("workspaceId", workspace), ("updateId", update)));
        await Match("trace", await InScenario("designer_scenario_trace"));

        static Guid Fixed(int number) => new($"10000000-0000-0000-0000-{number:D12}");

        // Names a value that the server generated, so the fixture is the same after every run.
        Guid Generated(JsonElement answer, string member, int number)
        {
            Guid value = answer.GetProperty(member).GetGuid();
            generated.Add(value.ToString("D"), Fixed(number).ToString("D"));
            return value;
        }

        Task Match(string operation, JsonElement answer) => WebPayload.MatchPackageAsync("designer", operation, answer, generated, cancellationToken);

        Task<JsonElement> Request(string tool, object request) => Call(tool, ("request", request));

        Task<JsonElement> InDomain(string tool, params (string Name, object Value)[] arguments) =>
            Call(tool, [("workspaceId", workspace), ("domainId", domain), .. arguments]);

        Task<JsonElement> InScenario(string tool, params (string Name, object Value)[] arguments) => InDomain(tool, [("scenarioId", "accept"), .. arguments]);

        async Task<JsonElement> Call(string tool, params (string Name, object Value)[] arguments)
        {
            CallToolResult result = await host.Client.CallToolAsync(tool, arguments.ToDictionary(argument => argument.Name, argument => (object?)argument.Value),
                cancellationToken: cancellationToken);
            await Assert.That(result.IsError == true).IsFalse().Because(
                string.Join(Environment.NewLine, result.Content.OfType<TextContentBlock>().Select(block => block.Text)));
            return result.StructuredContent!.Value;
        }
    }
}

using System.Text.Json;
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
/// Captures client-facing payloads from in-process module hosts and controlled dependencies.
/// </summary>
[Property("Boundary", "Contract")]
[Property("Requirement", "frontend-wire-payloads")]
public sealed class WirePayloadTests
{
    private static DesignerModule Sut => LocalDesignerModule.Create(NoDatabase.Path);

    [Test]
    public async Task DesignerRead_EmptyDefinitionsAndProviders_UseTheFrontendWireContract(CancellationToken cancellationToken)
    {
        await using WireFixture host = await WireFixture.StartAsync(Sut);
        await CatalogSeed.EnsureRepositoryAsync(host.DatabasePath, cancellationToken: cancellationToken);
        Dictionary<string, object?> arguments = new() { ["workspaceId"] = CatalogSeed.Workspace };
        foreach (string tool in new[] { "designer_domain_list", "designer_work_item_provider_list" })
        {
            CallToolResult result = await host.Client.CallToolAsync(tool, arguments, cancellationToken: cancellationToken);
            await WebPayload.MatchAsync(tool, "empty", result, cancellationToken);
        }
    }

    /// <summary>
    /// Captures the client payloads for a Designer scenario, its flows and their steps.
    /// </summary>
    [Test]
    public async Task Designer_CapturesTheScenarioAndFlowWorkflow(CancellationToken cancellationToken)
    {
        await using WireFixture host = await WireFixture.StartAsync(Sut, configure: services =>
        {
            DesignerTests.GitReader git = new();
            services.AddSingleton<IHostedGitSourceReader>(git);
            services.AddSingleton<IWorkspaceHostedRepositoryResolver>(git);
            services.AddSingleton<IWorkspaceCheckoutOriginReader, GitOriginQueryService>();
            services.AddSingleton<IWorkspaceHostedCheckoutBinding, WorkspaceHostedCheckoutBinding>();
            services.AddSingleton<IWorkspaceWorkItemProvider>(new DesignerTests.BoardProvider());
            services.AddSingleton<IHostActor>(new FixtureAssessmentActor());
        });
        await CatalogSeed.EnsureRepositoryAsync(host.DatabasePath, cancellationToken: cancellationToken);
        Guid workspace = CatalogSeed.Workspace;
        Guid flow = new("10000000-0000-0000-0000-000000000031");
        Guid step = new("10000000-0000-0000-0000-000000000032");
        ScenarioNarrative narrative = new ScenarioNarrative("Accept orders", new([], []), new("Sales", "Order arrives", [], []),
            [], [], [], "Order dossier") with
        { Placement = new("Intake", null, 0, 0) };
        Dictionary<string, string> generated = new();
        Task<JsonElement> Capture(string tool, Dictionary<string, object?> arguments, string scenario = "seeded") =>
            WebPayload.CaptureAsync(host.Client, tool, scenario, arguments, cancellationToken,
                value => WebPayload.Normalize(value, generated));

        CallToolResult saved = await host.Client.CallToolAsync("designer_domain_save", new Dictionary<string, object?>
        {
            ["workspaceId"] = workspace,
            ["input"] = new DomainInput("Orders", "Accept orders", null, null, null, "Draft")
        }, cancellationToken: cancellationToken);
        await Assert.That(saved.IsError == true).IsFalse();
        string domain = saved.StructuredContent!.Value.GetProperty("id").GetString()!;
        generated.Add(domain, "DOM-10000000-0000-0000-0000-000000000033");
        Dictionary<string, object?> scope = new() { ["workspaceId"] = workspace, ["domainId"] = domain };
        Dictionary<string, object?> scenario = new(scope) { ["scenarioId"] = "accept" };
        await Capture("designer_domain_list", new() { ["workspaceId"] = workspace });
        await Capture("designer_scenario_save", new()
        {
            ["request"] = new SaveScenario(workspace, domain, "accept", "Accept", narrative, NewProcessFlowId: flow)
        });
        await Capture("designer_scenario_list", scope);
        await Capture("designer_scenario_reorder", new()
        {
            ["request"] = new ReorderScenarios(workspace, domain, "Intake", [new("accept", 0)])
        });
        JsonElement process = await Capture("designer_flow_save", new()
        {
            ["request"] = new SaveProcessFlow(workspace, domain, flow, "Accept", null, null,
                ExpectedVersion: 0, Steps: [new(step, "Quote", "Confirm quote", 0)])
        });
        await Capture("designer_flow_read", new(scope) { ["flowId"] = flow });
        await Capture("designer_scenario_trace", scenario);
        CallToolResult board = await Call("designer_provider_register",
            new() { ["request"] = new RegisterDesignerProvider(workspace, "AzureDevOps", new("https://dev.azure.com/approved")) });
        Guid boardId = board.StructuredContent!.Value.GetProperty("id").GetGuid();
        generated.Add(boardId.ToString("D"), "10000000-0000-0000-0000-000000000034");
        await Capture("designer_work_item_provider_list", new() { ["workspaceId"] = workspace });
        JsonElement item = await WebPayload.CaptureAsync(host.Client, "designer_scenario_work_item_link", "seeded",
            new(scenario) { ["providerConnectionId"] = boardId, ["locator"] = "42" }, cancellationToken, value =>
            {
                generated.Add(value.GetProperty("referenceId").GetGuid().ToString("D"), "10000000-0000-0000-0000-000000000035");
                return WebPayload.Normalize(value, generated);
            });
        await Capture("designer_scenario_work_item_list", scenario);
        await Capture("designer_scenario_work_item_unlink", new(scenario) { ["referenceId"] = item.GetProperty("referenceId").GetGuid() });

        JsonElement requirement = (await Call("designer_requirement_link", new()
        {
            ["request"] = new LinkStepRequirement(workspace, step, "REQ-01", "Preserve quoted price.")
        })).StructuredContent!.Value.GetProperty("requirement");
        CallToolResult requirementItem = await Call("designer_requirement_work_item_link", new()
        {
            ["workspaceId"] = workspace,
            ["requirementId"] = "REQ-01",
            ["providerConnectionId"] = boardId,
            ["locator"] = "43"
        });
        generated.Add(requirementItem.StructuredContent!.Value.GetProperty("referenceId").GetGuid().ToString("D"),
            "10000000-0000-0000-0000-000000000039");
        CallToolResult gitHub = await Call("designer_provider_register",
            new() { ["request"] = new RegisterDesignerProvider(workspace, "github", new("https://github.com")) });
        Guid providerId = gitHub.StructuredContent!.Value.GetProperty("id").GetGuid();
        generated.Add(providerId.ToString("D"), "10000000-0000-0000-0000-000000000036");
        JsonElement source = (await Call("designer_git_source_register", new()
        {
            ["request"] = new RegisterGitSource(workspace, providerId, "energy/pricing")
        })).StructuredContent!.Value;
        Guid sourceId = source.GetProperty("id").GetGuid();
        generated.Add(sourceId.ToString("D"), "10000000-0000-0000-0000-000000000037");
        Guid updateId = new("10000000-0000-0000-0000-000000000038");
        const string head = "2222222222222222222222222222222222222222";
        await Call("designer_implementation_update_record", new()
        {
            ["request"] = new RecordImplementationUpdate(workspace, step, "REQ-01", sourceId, "refs/heads/main", head,
                requirement.GetProperty("descriptionVersion").GetString()!,
                process.GetProperty("steps")[0].GetProperty("descriptionVersion").GetString()!, null, updateId,
                ImplementationAssessment.Implemented, "Stores the quote.", null, [new("src/Pricing.cs", 1, 2, "Writes the quote.")])
        });
        await Capture("designer_implementation_update_read", new() { ["workspaceId"] = workspace, ["updateId"] = updateId });
        await Capture("designer_scenario_trace", scenario, "populated");

        async Task<CallToolResult> Call(string tool, Dictionary<string, object?> arguments)
        {
            CallToolResult result = await host.Client.CallToolAsync(tool, arguments, cancellationToken: cancellationToken);
            await Assert.That(result.IsError == true).IsFalse().Because(
                string.Join(Environment.NewLine, result.Content.OfType<TextContentBlock>().Select(block => block.Text)));
            return result;
        }
    }

    internal sealed class FixtureAssessmentActor : IHostActor
    {
        public string Name => "Fixture assessor";
    }
}

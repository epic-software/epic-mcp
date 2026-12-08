using System.Text.Json;
using Epic.Designer.Contracts;
using Epic.Testing;
using ModelContextProtocol.Client;
using ModelContextProtocol.Protocol;

namespace Epic.Process.Tests;

[ParallelGroup("Application")]
[ClassDataSource<ApplicationHost>(Shared = SharedType.PerTestSession)]
public sealed class DesignerWorkflowTests(ApplicationHost host)
{
    private McpClient Sut => host.Server.Client;

    [Test]
    [EpicRequirement("designer-process-workflow")]
    public async Task LinkRequirement_ReturnsAReceiptAndIncludesTheLinkInTheScenarioTrace(CancellationToken cancellationToken)
    {
        // Arrange
        Guid workspace = CatalogSeed.Workspace;
        var flow = Guid.NewGuid();
        var step = Guid.NewGuid();
        var narrative = new ScenarioNarrative("Accept orders", new([], []), new("Sales", "Order arrives", [], []),
            [], [], [], "Order dossier");
        CallToolResult saved = await Sut.CallToolAsync("designer_domain_save", new Dictionary<string, object?>
        {
            ["workspaceId"] = workspace,
            ["input"] = new DomainInput("Orders", "Accept orders", null, null, null, "Draft")
        }, cancellationToken: cancellationToken);
        string domain = saved.StructuredContent!.Value.GetProperty("id").GetString()!;
        await Sut.CallToolAsync("designer_scenario_save", new Dictionary<string, object?>
        {
            ["request"] = new SaveScenario(workspace, domain, "accept", "Accept", narrative, NewProcessFlowId: flow)
        }, cancellationToken: cancellationToken);
        await Sut.CallToolAsync("designer_flow_save", new Dictionary<string, object?>
        {
            ["request"] = new SaveProcessFlow(workspace, domain, flow, "Accept", null, null,
                ExpectedVersion: 0, Steps: [new(step, "Quote", "Confirm quote", 0)])
        }, cancellationToken: cancellationToken);

        // Act
        CallToolResult linked = await Sut.CallToolAsync("designer_requirement_link", new Dictionary<string, object?>
        {
            ["request"] = new LinkStepRequirement(workspace, step, "REQ-01", "Preserve quoted price.")
        }, cancellationToken: cancellationToken);
        CallToolResult read = await Sut.CallToolAsync("designer_scenario_trace", new Dictionary<string, object?>
        {
            ["workspaceId"] = workspace,
            ["domainId"] = domain,
            ["scenarioId"] = "accept"
        }, cancellationToken: cancellationToken);

        // Assert
        await Assert.That(linked.IsError).IsNotEqualTo(true);
        JsonElement receipt = linked.StructuredContent!.Value;
        await Assert.That(receipt.GetProperty("stepId").GetGuid()).IsEqualTo(step);
        await Assert.That(receipt.GetProperty("requirement").GetProperty("id").GetString()).IsEqualTo("REQ-01");
        await Assert.That(receipt.TryGetProperty("latestUpdates", out _)).IsFalse();

        await Assert.That(read.IsError).IsNotEqualTo(true);
        JsonElement link = await Assert.That(read.StructuredContent!.Value.GetProperty("requirements").EnumerateArray()).HasSingleItem();
        await Assert.That(link.GetProperty("stepId").GetGuid()).IsEqualTo(step);
        await Assert.That(link.GetProperty("requirement").GetProperty("id").GetString()).IsEqualTo("REQ-01");
    }

    /// <summary>
    /// Saves requested peers in catalogue order through the published create and preview tools.
    /// </summary>
    [Test]
    [EpicRequirement("designer-scenario-create-process")]
    public async Task CreateScenario_RegistersSixPeerScenariosWithDistinctRoots(CancellationToken cancellationToken)
    {
        Guid workspace = CatalogSeed.Workspace;
        CallToolResult savedDomain = await Sut.CallToolAsync("designer_domain_save", new Dictionary<string, object?>
        {
            ["workspaceId"] = workspace,
            ["input"] = new DomainInput($"Release {Guid.NewGuid():N}", "Release delivery", null, null, null, "Draft")
        }, cancellationToken: cancellationToken);
        await Assert.That(savedDomain.IsError).IsNotEqualTo(true);
        string domain = savedDomain.StructuredContent!.Value.GetProperty("id").GetString()!;
        string[] titles = ["Prepare candidate", "Verify beta", "Publish beta", "Promote stable", "Rotate key", "Recover release"];
        var roots = new Dictionary<string, Guid>(StringComparer.Ordinal);

        for (var position = 0; position < titles.Length; position++)
        {
            string title = titles[position];
            var narrative = new ScenarioNarrative(title, new([], []),
                new("Release owner", $"{title} was requested", [], [title]), [$"{title} completed"], [], [], "",
                new("Release delivery", null, 0, position));
            var plan = new ScenarioCreationPlan(workspace, domain, $"release-{position}", title, narrative,
                new("root", title, [new("run", title, $"Carry out {title}", 0)]));

            if (position == 0)
            {
                CallToolResult preview = await Sut.CallToolAsync("designer_scenario_preview", new Dictionary<string, object?>
                {
                    ["plan"] = plan
                }, cancellationToken: cancellationToken);
                await Assert.That(preview.IsError).IsNotEqualTo(true);
                await Assert.That((await Catalogue()).GetArrayLength()).IsEqualTo(0);
            }

            CallToolResult created = await Sut.CallToolAsync("designer_scenario_create", new Dictionary<string, object?>
            {
                ["plan"] = plan,
                ["idempotencyKey"] = Guid.NewGuid()
            }, cancellationToken: cancellationToken);
            await Assert.That(created.IsError).IsNotEqualTo(true);
            JsonElement receipt = created.StructuredContent!.Value;
            JsonElement saved = receipt.GetProperty("scenario");
            await Assert.That(saved.GetProperty("id").GetString()).IsEqualTo(plan.Id);
            Guid root = saved.GetProperty("processFlowId").GetGuid();
            roots.Add(plan.Id, root);
            JsonElement step = await Assert.That(receipt.GetProperty("steps").EnumerateArray()).HasSingleItem();
            CallToolResult flow = await Sut.CallToolAsync("designer_flow_read", new Dictionary<string, object?>
            {
                ["workspaceId"] = workspace,
                ["domainId"] = domain,
                ["flowId"] = root
            }, cancellationToken: cancellationToken);
            await Assert.That(flow.IsError).IsNotEqualTo(true);
            JsonElement retained = flow.StructuredContent!.Value;
            await Assert.That(retained.GetProperty("flow").GetProperty("id").GetGuid()).IsEqualTo(root);
            JsonElement retainedStep = await Assert.That(retained.GetProperty("steps").EnumerateArray()).HasSingleItem();
            await Assert.That(retainedStep.GetProperty("id").GetGuid()).IsEqualTo(step.GetProperty("id").GetGuid());
        }

        JsonElement catalogue = await Catalogue();
        await Assert.That(catalogue.EnumerateArray().Select(scenario => scenario.GetProperty("title").GetString()!))
            .IsEquivalentTo(titles, CollectionOrdering.Matching);
        await Assert.That(catalogue.EnumerateArray().Select(scenario =>
            scenario.GetProperty("narrative").GetProperty("placement").GetProperty("section").GetString()!).Distinct())
            .IsEquivalentTo(["Release delivery"], CollectionOrdering.Matching);
        foreach (JsonElement scenario in catalogue.EnumerateArray())
        {
            string id = scenario.GetProperty("id").GetString()!;
            await Assert.That(scenario.GetProperty("processFlowId").GetGuid()).IsEqualTo(roots[id]);
        }

        await Assert.That(roots.Values.Distinct().Count()).IsEqualTo(titles.Length);

        async Task<JsonElement> Catalogue()
        {
            CallToolResult list = await Sut.CallToolAsync("designer_scenario_list", new Dictionary<string, object?>
            {
                ["workspaceId"] = workspace,
                ["domainId"] = domain
            }, cancellationToken: cancellationToken);
            await Assert.That(list.IsError).IsNotEqualTo(true);
            return list.StructuredContent!.Value.GetProperty("scenarios");
        }
    }
}

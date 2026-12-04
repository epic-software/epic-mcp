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
}

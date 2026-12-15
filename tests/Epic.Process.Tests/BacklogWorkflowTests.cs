using System.Text.Json;
using Epic.Backlog;
using Epic.Database.Migrations;
using Epic.Designer.Contracts;
using Epic.Testing;
using Microsoft.EntityFrameworkCore;
using ModelContextProtocol.Protocol;

namespace Epic.Process.Tests;

/// <summary>
/// Proves a requirement authored before any process flow exists is available to both modules.
/// </summary>
[ParallelGroup("Application")]
public sealed class BacklogWorkflowTests
{
    /// <summary>
    /// Workspace supplies the launcher. Only explicitly selected views belong in its switcher.
    /// </summary>
    [Test]
    [EpicRequirement("backlog-launch")]
    [Arguments(false)]
    [Arguments(true)]
    public async Task OpenEpic_BacklogAlone_OffersOnlyTheSelectedViews(bool connected, CancellationToken cancellationToken)
    {
        // Arrange
        Dictionary<string, string?>? settings = connected
            ? new() { ["EPIC_HOSTED_URL"] = "https://epic.invalid", ["EPIC_HOSTED_CLIENT_ID"] = "client-one" }
            : null;
        await using ServerProcess server = await ServerProcess.StartAsync("backlog", extra: settings);

        // Act
        JsonElement probe = await server.ProbeAsync();
        CallToolResult result = await server.Client.CallToolAsync("epic_open", new Dictionary<string, object?> { ["module"] = "backlog" },
            cancellationToken: cancellationToken);

        // Assert
        JsonElement entry = result.StructuredContent!.Value;
        await Assert.That(entry.GetProperty("module").GetString()).IsEqualTo("backlog");
        await Assert.That(entry.GetProperty("enabledModules").EnumerateArray().Select(id => id.GetString()!))
            .IsEquivalentTo(["backlog"], CollectionOrdering.Matching);
        await Assert.That(probe.GetProperty("initializationCounts").EnumerateObject().Select(item => item.Name))
            .IsEquivalentTo(["workspace", "backlog"], CollectionOrdering.Matching);
        await Assert.That(entry.GetProperty("indexConnected").GetBoolean()).IsEqualTo(connected);
    }

    /// <summary>
    /// Direct scenario links do not depend on a fake process step or a second copy of the requirement.
    /// </summary>
    [Test]
    [EpicRequirement("backlog-scenario")]
    public async Task ScenarioWithoutFlow_UsesSharedWordingAndReversibleLinks(CancellationToken cancellationToken)
    {
        // Other Designer workflows change the catalogue between reads. Give this optimistic edit a private workspace.
        await using ServerProcess server = await ServerProcess.StartAsync("backlog,designer", seedCatalog: true);
        Guid workspace = CatalogSeed.Workspace;
        async Task<JsonElement> Call(string tool, Dictionary<string, object?> args)
        {
            CallToolResult result = await server.Client.CallToolAsync(tool, args, cancellationToken: cancellationToken);
            return result.StructuredContent ?? throw new InvalidOperationException(string.Join(" ", result.Content.OfType<TextContentBlock>().Select(c => c.Text)));
        }

        JsonElement domain = await Call("designer_domain_save", new()
        {
            ["workspaceId"] = workspace,
            ["input"] = new DomainInput("Dispatch", "Route parcels", null, null, null, "Draft")
        });
        string context = domain.GetProperty("id").GetString()!;
        var narrative = new ScenarioNarrative("Dispatch parcel", new([], []), new("Warehouse", "Packed", [], []), [], [], [], "Manifest");
        await Call("designer_scenario_save", new() { ["request"] = new SaveScenario(workspace, context, "route", "Route parcel", narrative) });
        // A broken narrative must not prevent planning or validating a link to its retained identity.
        await using (EpicDbContext database = EpicDbContextFactory.Create(Path.ChangeExtension(server.ShutdownPath, ".db")))
        {
            int changed = await database.Database.ExecuteSqlAsync(
                $"UPDATE DesignerScenarios SET Narrative = 'null' WHERE DomainId = {context} AND Id = 'route'", cancellationToken);
            await Assert.That(changed).IsEqualTo(1);
        }

        await Call("backlog_requirement_save", new()
        {
            ["workspaceId"] = workspace,
            ["storage"] = "local",
            ["requirement"] = new RequirementChange(Guid.NewGuid(), "dispatch", "Keep a route")
        });
        JsonElement catalogue = await Call("designer_requirement_list", new() { ["workspaceId"] = workspace });
        await Assert.That(catalogue.GetProperty("requirements").EnumerateArray().Any(r =>
            r.GetProperty("id").GetString() == "DISPATCH" && r.GetProperty("description").GetString() == "Keep a route")).IsTrue();

        async Task<BacklogView> Read() => (await Call("backlog_read", new() { ["workspaceId"] = workspace, ["storage"] = "local" }))
            .GetProperty("data").Deserialize<BacklogView>(JsonSerializerOptions.Web)!;
        BacklogView view = await Read();
        await Assert.That(view.Scenarios.Any(s => s.DomainId == context && s.ScenarioId == "route")).IsTrue();
        foreach (bool linked in new[] { true, false })
        {
            await Call("backlog_change", new()
            {
                ["workspaceId"] = workspace,
                ["storage"] = "local",
                ["change"] = new PlanChange(Guid.NewGuid(), view.Version, Scenario: new("DISPATCH", context, "route", linked))
            });
            view = await Read();
            await Assert.That(view.Plan.Scenarios.Any(s => s.RequirementId == "DISPATCH" && s.ScenarioId == "route")).IsEqualTo(linked);
        }
    }
}

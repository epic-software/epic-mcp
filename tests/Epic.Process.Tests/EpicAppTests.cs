using System.Text.Json;
using Epic.Testing;
using ModelContextProtocol.Client;
using ModelContextProtocol.Protocol;

namespace Epic.Process.Tests;

[Property("Requirement", "open-epic")]
[ParallelGroup("Application")]
[ClassDataSource<ApplicationHost>(Shared = SharedType.PerTestSession)]
public sealed class EpicAppTests(ApplicationHost host)
{
    private McpClient Sut => host.Server.Client;

    [Test]
    [Arguments(null, "designer")]
    [Arguments("workspace", "workspace")]
    [Arguments("index", "index")]
    [Arguments("designer", "designer")]
    [Arguments("backlog", "backlog")]
    [EpicRequirement("designer-module-selection")]
    [EpicRequirement("backlog-launch")]
    public async Task OpenEpic_OpensTheRequestedOrDefaultViewInSwitcherOrder(string? requested, string expected, CancellationToken cancellationToken)
    {
        // Arrange
        Dictionary<string, object?>? arguments = requested is null ? null : new() { ["module"] = requested };

        // Act
        CallToolResult result = await Sut.CallToolAsync("epic_open", arguments, cancellationToken: cancellationToken);

        // Assert
        JsonElement entry = result.StructuredContent!.Value;
        await Assert.That(entry.GetProperty("module").GetString()).IsEqualTo(expected);
        await Assert.That(entry.GetProperty("enabledModules").EnumerateArray().Select(id => id.GetString()!))
            .IsEquivalentTo(["workspace", "index", "designer", "backlog"], CollectionOrdering.Matching);
    }

    [Test]
    [EpicRequirement("designer-module-selection")]
    [EpicRequirement("backlog-launch")]
    public async Task OpenEpic_NameThatIsNoView_IsRefusedWithTheViews(CancellationToken cancellationToken)
    {
        // Arrange
        var arguments = new Dictionary<string, object?> { ["module"] = "reviews" };

        // Act
        CallToolResult result = await Sut.CallToolAsync("epic_open", arguments, cancellationToken: cancellationToken);

        // Assert
        await Assert.That(result.IsError).IsTrue();
        await Assert.That(result.Content.OfType<TextContentBlock>().Single().Text).Contains("'module' must be one of: workspace, index, designer, backlog.", StringComparison.Ordinal);
    }

    [Test]
    [EpicRequirement("designer-module-selection")]
    public async Task ListTools_AppClient_AdvertisesOneThreadLauncher(CancellationToken cancellationToken)
    {
        // Arrange
        const string entrypoints = "openai/ui";

        // Act
        IList<McpClientTool> tools = await Sut.ListToolsAsync(cancellationToken: cancellationToken);

        // Assert
        await Assert.That(tools.Where(tool => tool.ProtocolTool.Meta?[entrypoints]?["entrypoints"] is not null)
            .Select(tool => tool.Name)).IsEquivalentTo(["epic_open"]);
    }
}

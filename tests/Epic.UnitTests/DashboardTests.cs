using System.Text.Json;
using System.Text.Json.Nodes;
using Epic.Mcp.Host;
using ModelContextProtocol.Protocol;

namespace Epic.UnitTests;

public sealed class DashboardTests
{
    [Test]
    [Arguments(null, "app", true)]
    [Arguments("ui://epic/dashboard", "app", true)]
    [Arguments("ui://epic/other", "app", false)]
    [Arguments("ui://epic/dashboard", "model", false)]
    public async Task IsAppTool_UsesDashboardVisibilityAndResource(string? resource, string visibility, bool allowed)
    {
        // Arrange
        var tool = new Tool
        {
            Name = "fixture",
            InputSchema = JsonSerializer.SerializeToElement(new { type = "object" }),
            Meta = new JsonObject { ["ui"] = new JsonObject { ["resourceUri"] = resource, ["visibility"] = new JsonArray(visibility) } }
        };

        // Act
        bool result = Dashboard.IsAppTool(tool, "ui://epic/dashboard");

        // Assert
        await Assert.That(result).IsEqualTo(allowed);
    }
}

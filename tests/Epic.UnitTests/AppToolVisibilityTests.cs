using System.Text.Json;
using System.Text.Json.Nodes;
using Epic.Mcp;
using ModelContextProtocol.Protocol;

namespace Epic.UnitTests;

/// <summary>
/// Verifies which tools count as declared for the app view alone.
/// </summary>
[Property("Requirement", "mcp-app-only-tools")]
public sealed class AppToolVisibilityTests
{
    private static Func<Tool, bool> Sut => AppToolVisibility.IsAppOnly;

    /// <summary>
    /// Treats a tool as app-only when its visibility list is declared and leaves the model out.
    /// </summary>
    /// <param name="meta">The tool's <c>_meta</c> object, or null when the tool has none.</param>
    /// <param name="expected">Whether the tool is for the app view alone.</param>
    [Test]
    [Arguments("""{"ui":{"resourceUri":"ui://epic/app.html","visibility":["app"]}}""", true)]
    [Arguments("""{"ui":{"visibility":[]}}""", true)]
    [Arguments("""{"ui":{"resourceUri":"ui://epic/app.html","visibility":["model","app"]}}""", false)]
    [Arguments("""{"ui":{"visibility":["model"]}}""", false)]
    [Arguments("""{"ui":{"resourceUri":"ui://epic/app.html"}}""", false)]
    [Arguments("""{"ui":{"visibility":"app"}}""", false)]
    [Arguments("""{"openai/ui":{"entrypoints":[]}}""", false)]
    [Arguments(null, false)]
    public async Task IsAppOnly_DeclaredVisibility_RequiresAListWithoutTheModel(string? meta, bool expected)
    {
        // Arrange
        using var schema = JsonDocument.Parse("""{"type":"object"}""");
        var tool = new Tool { Name = "probe", InputSchema = schema.RootElement.Clone(), Meta = meta is null ? null : JsonNode.Parse(meta)!.AsObject() };

        // Act
        var actual = Sut(tool);

        // Assert
        await Assert.That(actual).IsEqualTo(expected);
    }
}

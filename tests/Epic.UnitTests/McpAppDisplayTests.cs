using System.Text.Json;
using Epic.Mcp;
using ModelContextProtocol.Protocol;

namespace Epic.UnitTests;

/// <summary>
/// Verifies that view-opening tools read app support from what the client declared at initialize.
/// </summary>
[Property("Requirement", "mcp-app-display")]
public sealed class McpAppDisplayTests
{
    private static Func<ClientCapabilities?, bool> Sut => McpAppDisplay.IsAvailable;

    /// <summary>
    /// Accepts only a declared MCP Apps extension that takes app HTML, using the shapes real clients send.
    /// </summary>
    /// <param name="capabilities">Client capabilities as sent in the initialize request.</param>
    /// <param name="expected">Whether a view can be displayed.</param>
    [Test]
    [Arguments("""{"extensions":{"io.modelcontextprotocol/ui":{"mimeTypes":["text/html;profile=mcp-app"]}}}""", true)]
    [Arguments("""{"extensions":{"io.modelcontextprotocol/ui":{"mimeTypes":["text/html;profile=mcp-app","text/html+skybridge"]}}}""", true)]
    [Arguments("""{"extensions":{"io.modelcontextprotocol/ui":{}}}""", true)]
    [Arguments("""{"extensions":{"io.modelcontextprotocol/ui":{"mimeTypes":["text/html+skybridge"]}}}""", false)]
    [Arguments("""{"roots":{"listChanged":true},"elicitation":{}}""", false)]
    [Arguments("{}", false)]
    public async Task IsAvailable_DeclaredCapabilities_RequireTheAppsExtensionForAppHtml(string capabilities, bool expected)
    {
        // Arrange

        // Act
        var actual = Sut(JsonSerializer.Deserialize<ClientCapabilities>(capabilities));

        // Assert
        await Assert.That(actual).IsEqualTo(expected);
    }

    /// <summary>
    /// Treats a client whose capabilities are unknown as unable to display a view.
    /// </summary>
    [Test]
    public async Task IsAvailable_UnknownCapabilities_ReportsThatNoViewCanBeDisplayed()
    {
        // Arrange

        // Act
        var actual = Sut(null);

        // Assert
        await Assert.That(actual).IsFalse();
    }

    /// <summary>
    /// Names the view, the kind of client that shows it and the browser launcher.
    /// </summary>
    [Test]
    public async Task Unavailable_NamedView_SaysWhereTheViewIsAvailable()
    {
        // Arrange

        // Act
        var text = McpAppDisplay.Unavailable("Epic Index app", "./epic.ps1 index");

        // Assert
        await Assert.That(text).StartsWith("This client cannot display the Epic Index app.", StringComparison.Ordinal);
        await Assert.That(text).Contains("a client that supports MCP Apps", StringComparison.Ordinal);
        await Assert.That(text).Contains("./epic.ps1 index", StringComparison.Ordinal);
    }
}

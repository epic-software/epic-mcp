using System.Text.Json;
using Epic.Mcp;
using ModelContextProtocol.Protocol;
using Xunit;

namespace Epic.UnitTests;

/// <summary>
/// Verifies that view-opening tools read app support from what the client declared at initialize.
/// </summary>
[Trait("Requirement", "mcp-app-display")]
public sealed class McpAppDisplayTests
{
    /// <summary>
    /// Accepts only a declared MCP Apps extension that takes app HTML, using the shapes real clients send.
    /// </summary>
    /// <param name="capabilities">Client capabilities as sent in the initialize request.</param>
    /// <param name="expected">Whether a view can be displayed.</param>
    [Theory]
    [InlineData("""{"extensions":{"io.modelcontextprotocol/ui":{"mimeTypes":["text/html;profile=mcp-app"]}}}""", true)]
    [InlineData("""{"extensions":{"io.modelcontextprotocol/ui":{"mimeTypes":["text/html;profile=mcp-app","text/html+skybridge"]}}}""", true)]
    [InlineData("""{"extensions":{"io.modelcontextprotocol/ui":{}}}""", true)]
    [InlineData("""{"extensions":{"io.modelcontextprotocol/ui":{"mimeTypes":["text/html+skybridge"]}}}""", false)]
    [InlineData("""{"roots":{"listChanged":true},"elicitation":{}}""", false)]
    [InlineData("{}", false)]
    public void IsAvailable_DeclaredCapabilities_RequireTheAppsExtensionForAppHtml(string capabilities, bool expected) =>
        Assert.Equal(expected, McpAppDisplay.IsAvailable(JsonSerializer.Deserialize<ClientCapabilities>(capabilities)));

    /// <summary>
    /// Treats a client whose capabilities are unknown as unable to display a view.
    /// </summary>
    [Fact]
    public void IsAvailable_UnknownCapabilities_ReportsThatNoViewCanBeDisplayed() =>
        Assert.False(McpAppDisplay.IsAvailable(null));

    /// <summary>
    /// Names the view, the kind of client that shows it and the browser launcher.
    /// </summary>
    [Fact]
    public void Unavailable_NamedView_SaysWhereTheViewIsAvailable()
    {
        var text = McpAppDisplay.Unavailable("Epic Index app", "./epic.ps1 index");

        Assert.StartsWith("This client cannot display the Epic Index app.", text, StringComparison.Ordinal);
        Assert.Contains("a client that supports MCP Apps", text, StringComparison.Ordinal);
        Assert.Contains("./epic.ps1 index", text, StringComparison.Ordinal);
    }
}

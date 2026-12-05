using System.Text.Json;
using Epic.Mcp;
using ModelContextProtocol.Protocol;

namespace Epic.UnitTests;

/// <summary>
/// Verifies the one result shape every module's tools return.
/// </summary>
[Property("Requirement", "mcp-tool-results")]
public sealed class ToolResultsTests
{
    private sealed record Answer(int Count, string? Note);

    /// <summary>
    /// A result without a summary carries its data twice: as structured content and as the same JSON in one text block.
    /// </summary>
    [Test]
    public async Task Ok_WithoutSummary_CarriesTheJsonAsItsOnlyTextBlock()
    {
        // Arrange
        var value = new Answer(3, null);

        // Act
        CallToolResult actual = ToolResults.Ok(value);

        // Assert
        await Assert.That(actual.IsError == true).IsFalse();
        await Assert.That(actual.StructuredContent!.Value.GetRawText()).IsEqualTo("""{"count":3,"note":null}""");
        TextContentBlock json = (await Assert.That((await Assert.That(actual.Content).HasSingleItem())!).IsTypeOf<TextContentBlock>())!;
        await Assert.That(json.Text).IsEqualTo("""{"count":3,"note":null}""");
    }

    /// <summary>
    /// A summary does not replace the data: it comes first and the JSON stays the last text block.
    /// </summary>
    [Test]
    public async Task Ok_WithSummary_PutsTheSummaryFirstAndTheJsonLast()
    {
        // Arrange
        var value = new Answer(3, "kept");

        // Act
        CallToolResult actual = ToolResults.Ok(value, "Three items were found.");

        // Assert
        string[] blocks = [.. actual.Content.Cast<TextContentBlock>().Select(block => block.Text)];
        await Assert.That(blocks).IsEquivalentTo(new[] { "Three items were found.", """{"count":3,"note":"kept"}""" }, CollectionOrdering.Matching);
        using var parsed = JsonDocument.Parse(blocks[^1]);
        await Assert.That(JsonElement.DeepEquals(parsed.RootElement, actual.StructuredContent!.Value)).IsTrue();
    }

    /// <summary>
    /// A blank summary says nothing, so it adds no block.
    /// </summary>
    /// <param name="summary">A summary without text.</param>
    [Test]
    [Arguments("")]
    [Arguments("  ")]
    public async Task Ok_BlankSummary_AddsNoBlock(string summary)
    {
        // Arrange
        var value = new Answer(1, null);

        // Act
        CallToolResult actual = ToolResults.Ok(value, summary);

        // Assert
        await Assert.That(actual.Content).HasSingleItem();
    }
}

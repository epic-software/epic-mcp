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

    /// <summary>
    /// A failure states its write outcome in metadata and never in structured content, which belongs to the tool's output schema.
    /// </summary>
    /// <param name="outcome">The outcome the failure states.</param>
    /// <param name="expected">The wire value an app reads.</param>
    [Test]
    [Arguments(WriteOutcome.Rejected, "Rejected")]
    [Arguments(WriteOutcome.NotCommitted, "NotCommitted")]
    [Arguments(WriteOutcome.Unknown, "Unknown")]
    public async Task Error_WithWriteOutcome_StatesItInMetadataAlone(WriteOutcome outcome, string expected)
    {
        // Arrange
        const string message = "The write did not complete.";

        // Act
        CallToolResult actual = ToolResults.Error(ModuleFailure.Unavailable, message, outcome);

        // Assert
        await Assert.That(actual.IsError).IsTrue();
        await Assert.That(actual.StructuredContent).IsNull();
        await Assert.That(actual.Meta?[ToolResults.WriteOutcomeKey]?.GetValue<string>()).IsEqualTo(expected);
        await Assert.That(actual.Meta?[ToolResults.FailureKey]?["writeOutcome"]?.GetValue<string>()).IsEqualTo(expected);
        TextContentBlock text = (await Assert.That((await Assert.That(actual.Content).HasSingleItem())!).IsTypeOf<TextContentBlock>())!;
        await Assert.That(text.Text).IsEqualTo(message);
        await Assert.That(ToolResults.WriteOutcomeOf(actual)).IsEqualTo(outcome);
    }

    /// <summary>
    /// The classification a caller of the factory states selects the code a client matches on.
    /// </summary>
    /// <param name="failure">The classification the failure states.</param>
    /// <param name="code">The stable code on the wire.</param>
    [Test]
    [Arguments(ModuleFailure.Unavailable, "MOD101")]
    [Arguments(ModuleFailure.OutcomeUnknown, "MOD102")]
    [Arguments(ModuleFailure.Validation, "MOD103")]
    [Arguments(ModuleFailure.NotFound, "MOD104")]
    [Arguments(ModuleFailure.Conflict, "MOD105")]
    [Arguments(ModuleFailure.Forbidden, "MOD106")]
    [Arguments(ModuleFailure.Throttled, "MOD107")]
    public async Task Error_Classification_SelectsTheCode(ModuleFailure failure, string code)
    {
        // Arrange

        // Act
        CallToolResult actual = ToolResults.Error(failure, "Not allowed.", WriteOutcome.Rejected);

        // Assert
        await Assert.That(actual.IsError).IsTrue();
        await Assert.That(actual.StructuredContent).IsNull();
        await Assert.That(actual.Meta?[ToolResults.FailureKey]?["code"]?.GetValue<string>()).IsEqualTo(code);
        await Assert.That(actual.Meta?[ToolResults.FailureKey]?["failure"]?.GetValue<string>()).IsEqualTo(failure.ToString());
        await Assert.That(ToolResults.WriteOutcomeOf(actual)).IsEqualTo(WriteOutcome.Rejected);
    }

    /// <summary>
    /// A plain failure settles nothing about a write, so it states no outcome.
    /// </summary>
    [Test]
    public async Task Error_WithoutWriteOutcome_StatesNone()
    {
        // Arrange

        // Act
        CallToolResult actual = ToolResults.Error(ModuleFailure.Validation, "Something failed.");

        // Assert
        await Assert.That(actual.IsError).IsTrue();
        await Assert.That(actual.StructuredContent).IsNull();
        await Assert.That(actual.Meta?[ToolResults.FailureKey]?["code"]?.GetValue<string>()).IsEqualTo("MOD103");
        await Assert.That(ToolResults.WriteOutcomeOf(actual)).IsNull();
    }

    /// <summary>
    /// Metadata that does not hold one of the three wire values states no outcome.
    /// </summary>
    /// <param name="meta">The result metadata as JSON.</param>
    [Test]
    [Arguments("""{}""")]
    [Arguments("""{"epic/writeOutcome":"rejected"}""")]
    [Arguments("""{"epic/writeOutcome":"1"}""")]
    [Arguments("""{"epic/writeOutcome":1}""")]
    [Arguments("""{"epic/writeOutcome":null}""")]
    [Arguments("""{"writeOutcome":"Rejected"}""")]
    public async Task WriteOutcomeOf_MetadataWithoutAWireValue_ReportsNone(string meta)
    {
        // Arrange
        var result = new CallToolResult { IsError = true, Meta = System.Text.Json.Nodes.JsonNode.Parse(meta)!.AsObject() };

        // Act
        WriteOutcome? actual = ToolResults.WriteOutcomeOf(result);

        // Assert
        await Assert.That(actual).IsNull();
    }
}

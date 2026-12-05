using System.Text.Json;
using System.Text.Json.Nodes;
using ModelContextProtocol.Protocol;

namespace Epic.Testing;

/// <summary>
/// Compares the tool payload with the fixture consumed by the frontend parser.
/// </summary>
internal static class WebPayload
{
    private static readonly JsonSerializerOptions FixtureJson = new() { WriteIndented = true };

    /// <summary>
    /// Captures a new fixture only when the explicit regeneration switch is set.
    /// </summary>
    internal static async Task MatchAsync(string tool, string scenario, CallToolResult result, CancellationToken cancellationToken)
    {
        await Assert.That(result.IsError == true).IsFalse().Because(
            string.Join(Environment.NewLine, result.Content.OfType<TextContentBlock>().Select(block => block.Text)));
        JsonElement actual = result.StructuredContent ?? throw new InvalidOperationException("Expected a structured payload.");
        string folder = Path.Combine(RepositoryPaths.Root, "tests", "Payloads", tool);
        string file = Path.Combine(folder, scenario + ".json");
        if (Environment.GetEnvironmentVariable("EPIC_REGENERATE_WEB_PAYLOADS") == "1")
        {
            Directory.CreateDirectory(folder);
            string formatted = JsonSerializer.Serialize(actual, FixtureJson);
            await File.WriteAllTextAsync(file, formatted.ReplaceLineEndings("\r\n") + "\r\n", cancellationToken);
        }

        string expected = await File.ReadAllTextAsync(file, cancellationToken);
        await Assert.That(JsonNode.DeepEquals(JsonNode.Parse(expected), JsonNode.Parse(actual.GetRawText())))
            .IsTrue().Because($"The {tool}/{scenario} wire payload changed. Expected {expected}; received {actual.GetRawText()}");
    }
}

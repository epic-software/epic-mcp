using System.Collections.Concurrent;
using System.Text.Encodings.Web;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;
using ModelContextProtocol.Client;
using ModelContextProtocol.Protocol;

namespace Epic.Testing;

/// <summary>
/// Compares the tool payload with the fixture consumed by the frontend parser.
/// </summary>
internal static partial class WebPayload
{
    private static readonly JsonSerializerOptions s_fixtureJson = new() { WriteIndented = true, Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping };
    private static readonly ConcurrentDictionary<string, byte> s_captured = new(StringComparer.Ordinal);
    private static readonly object s_captureLog = new();

    /// <summary>
    /// Captures a new fixture only when the explicit regeneration switch is set.
    /// </summary>
    internal static async Task MatchAsync(string tool, string scenario, CallToolResult result, CancellationToken cancellationToken,
        Func<JsonElement, JsonElement>? normalize = null)
    {
        JsonElement value = await ReadAsync(result);
        await MatchAsync(tool, scenario, normalize?.Invoke(value) ?? value, cancellationToken);
    }

    /// <summary>
    /// Compares the tool payload with the canonical envelope that a shared frontend package publishes for every adapter.
    /// </summary>
    internal static async Task MatchPackageAsync(string feature, string operation, CallToolResult result,
        IReadOnlyDictionary<string, string> replacements, CancellationToken cancellationToken) =>
        await MatchPackageAsync(feature, operation, await ReadAsync(result), replacements, cancellationToken);

    /// <summary>
    /// Compares a payload that the test already read from its tool result.
    /// </summary>
    internal static Task MatchPackageAsync(string feature, string operation, JsonElement answer,
        IReadOnlyDictionary<string, string> replacements, CancellationToken cancellationToken)
    {
        string file = Path.Combine(RepositoryPaths.Root, "src", "web-features", feature, "fixtures", operation + ".json");
        return MatchFileAsync(file, feature + "/" + operation, Normalize(answer, replacements), cancellationToken);
    }

    private static async Task MatchFileAsync(string file, string name, JsonElement actual, CancellationToken cancellationToken)
    {
        if (Environment.GetEnvironmentVariable("EPIC_REGENERATE_WEB_PAYLOADS") == "1")
        {
            Directory.CreateDirectory(Path.GetDirectoryName(file)!);
            string formatted = JsonSerializer.Serialize(actual, s_fixtureJson);
            await File.WriteAllTextAsync(file, formatted.ReplaceLineEndings("\r\n") + "\r\n", cancellationToken);
        }

        string expected = await File.ReadAllTextAsync(file, cancellationToken);
        await Assert.That(JsonNode.DeepEquals(JsonNode.Parse(expected), JsonNode.Parse(actual.GetRawText())))
            .IsTrue().Because($"The {name} wire payload changed. Expected {expected}; received {actual.GetRawText()}");
    }

    private static async Task MatchAsync(string tool, string scenario, JsonElement actual, CancellationToken cancellationToken)
    {
        string file = Path.Combine(RepositoryPaths.Root, "tests", "Payloads", tool, scenario + ".json");
        await MatchFileAsync(file, tool + "/" + scenario, actual, cancellationToken);
        if (Environment.GetEnvironmentVariable("EPIC_WEB_PAYLOAD_CAPTURE_DIR") is { } directory && s_captured.TryAdd(tool + "/" + scenario, 0))
        {
            lock (s_captureLog)
            {
                string log = Path.Combine(directory, typeof(WebPayload).Assembly.GetName().Name + ".log");
                File.AppendAllText(log, tool + "/" + scenario + ".json\r\n");
            }
        }
    }

    /// <summary>
    /// Compares the successful payload after replacing values generated for this fixture run.
    /// </summary>
    internal static async Task<JsonElement> CaptureAsync(McpClient client, string tool, string scenario,
        Dictionary<string, object?> arguments, CancellationToken cancellationToken,
        Func<JsonElement, JsonElement>? normalize = null)
    {
        CallToolResult result = await client.CallToolAsync(tool, arguments, cancellationToken: cancellationToken);
        JsonElement actual = await ReadAsync(result);
        await MatchAsync(tool, scenario, normalize?.Invoke(actual) ?? actual, cancellationToken);
        return actual;
    }

    /// <summary>
    /// Replaces known generated values and the date and time of ISO timestamps so snapshots are portable across runs.
    /// </summary>
    /// <remarks>A timestamp keeps its offset designator (Z, +00:00 or none), so a changed offset still fails the comparison.</remarks>
    internal static JsonElement Normalize(JsonElement payload, IReadOnlyDictionary<string, string> replacements)
    {
        JsonNode node = JsonNode.Parse(payload.GetRawText())!;
        foreach (JsonValue value in DescendantStrings(node))
        {
            string original = value.GetValue<string>();
            if (replacements.TryGetValue(original, out string? replacement))
            {
                value.ReplaceWith(JsonValue.Create(replacement));
            }
            else if (Timestamp().Match(original) is { Success: true } timestamp)
            {
                value.ReplaceWith(JsonValue.Create("2026-01-01T00:00:00" + timestamp.Groups["offset"].Value));
            }
        }

        return JsonSerializer.SerializeToElement(node);
    }

    [GeneratedRegex(@"^\d{4}-\d{2}-\d{2}T\d{2}:\d{2}:\d{2}(?:\.\d+)?(?<offset>Z|[+-]\d{2}:\d{2})?$", RegexOptions.CultureInvariant)]
    private static partial Regex Timestamp();

    private static IEnumerable<JsonValue> DescendantStrings(JsonNode? node) => node switch
    {
        JsonValue value when value.GetValueKind() == JsonValueKind.String => [value],
        JsonObject obj => obj.SelectMany(pair => DescendantStrings(pair.Value)).ToArray(),
        JsonArray array => array.SelectMany(DescendantStrings).ToArray(),
        _ => []
    };

    private static async Task<JsonElement> ReadAsync(CallToolResult result)
    {
        await Assert.That(result.IsError == true).IsFalse().Because(
            string.Join(Environment.NewLine, result.Content.OfType<TextContentBlock>().Select(block => block.Text)));
        return result.StructuredContent ?? throw new InvalidOperationException("Expected a structured payload.");
    }
}

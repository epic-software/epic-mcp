using System.Text.Json;
using System.Text.Json.Nodes;
using ModelContextProtocol;
using ModelContextProtocol.Protocol;

namespace Epic.Mcp.Launch;

/// <summary>
/// Writes the answers of an opening view into the result of the tool that opens the app.
/// </summary>
/// <remarks>
/// The answers travel in <c>_meta</c> and never in the content of the result. A client hands the content to the
/// model and the whole result to the app, so the app gets the answers and the model does not read them a second
/// time next to the summary of the launch.
/// </remarks>
public static class AppLaunchAnswers
{
    /// <summary>
    /// Names the member of <c>_meta</c> that holds the answers.
    /// </summary>
    public const string MetaKey = "epic/launchAnswers";

    /// <summary>
    /// Adds the answers to a launch result.
    /// </summary>
    /// <remarks>
    /// The member is an object with <c>readAt</c>, the moment of the reads, and <c>answers</c>, a list of
    /// <c>tool</c>, <c>arguments</c> and <c>result</c>. The moment is in universal time, to the second. The app shows it, because a client can show the same
    /// result again later. A successful answer keeps its structured content and loses its text blocks, which repeat
    /// the same JSON for a client that reads no structured content. A failed answer keeps everything: its message is
    /// its text block. A launch without answers is left as it is.
    /// </remarks>
    /// <param name="launch">The result of the tool that opens the app. Its <c>_meta</c> gains the member.</param>
    /// <param name="answers">The reads of the opening view with their results, in the order they were made.</param>
    /// <param name="readAt">The moment the reads were made.</param>
    /// <exception cref="ArgumentNullException"><paramref name="launch"/> or <paramref name="answers"/> is <see langword="null"/>.</exception>
    public static void Attach(CallToolResult launch, IReadOnlyList<AppLaunchAnswer> answers, DateTimeOffset readAt)
    {
        ArgumentNullException.ThrowIfNull(launch);
        ArgumentNullException.ThrowIfNull(answers);
        if (answers.Count == 0)
        {
            return;
        }

        var written = new JsonArray();
        foreach (AppLaunchAnswer answer in answers)
        {
            written.Add(new JsonObject
            {
                ["tool"] = answer.Tool,
                ["arguments"] = answer.Arguments.DeepClone(),
                ["result"] = JsonSerializer.SerializeToNode(WithoutRepeatedText(answer.Result), McpJsonUtilities.DefaultOptions)
            });
        }

        launch.Meta ??= new JsonObject();
        // Whole seconds in universal time: a form that every reader of a date-time takes.
        launch.Meta[MetaKey] = new JsonObject
        {
            ["readAt"] = JsonValue.Create(DateTimeOffset.FromUnixTimeSeconds(readAt.ToUnixTimeSeconds())),
            ["answers"] = written
        };
    }

    private static CallToolResult WithoutRepeatedText(CallToolResult result) => result.IsError == true || result.StructuredContent is null
        ? result
        : new() { StructuredContent = result.StructuredContent, Content = [], Meta = result.Meta };
}

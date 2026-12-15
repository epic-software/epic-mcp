using System.Text.Json;
using System.Text.Json.Nodes;
using Epic.Mcp.Launch;
using Epic.Testing;
using ModelContextProtocol.Protocol;

namespace Epic.UnitTests.Launch;

/// <summary>
/// Verifies how the answers of an opening view are written into the result of the tool that opens the app.
/// </summary>
public sealed class AppLaunchAnswersTests
{
    private static readonly DateTimeOffset s_readAt = new(2026, 12, 15, 10, 30, 0, TimeSpan.Zero);

    private static Action<CallToolResult, IReadOnlyList<AppLaunchAnswer>, DateTimeOffset> Sut => AppLaunchAnswers.Attach;

    /// <summary>
    /// A successful answer travels with its tool, its arguments and its structured content, next to the moment of
    /// the reads. Its text block repeats the structured content, so it is left out, and the empty content stays
    /// because the app reads no result without one.
    /// </summary>
    [Test]
    [EpicRequirement("mcp-app-display")]
    public async Task Attach_SuccessfulAnswer_WritesTheMomentAndTheAnswerWithoutItsRepeatedText()
    {
        // Arrange
        var launch = new CallToolResult { Content = [new TextContentBlock { Text = "Epic Index is open." }] };
        JsonElement listed = JsonSerializer.SerializeToElement(new { indexes = new[] { "notes" } });
        var answer = new AppLaunchAnswer("index_catalog", new JsonObject { ["storage"] = "local" },
            new CallToolResult { StructuredContent = listed, Content = [new TextContentBlock { Text = listed.GetRawText() }] });

        // Act
        Sut(launch, [answer], s_readAt);

        // Assert
        await Assert.That(Written(launch)).IsEqualTo(Normalized("""
            {"readAt":"2026-12-15T10:30:00+00:00","answers":[{"tool":"index_catalog","arguments":{"storage":"local"},
            "result":{"content":[],"structuredContent":{"indexes":["notes"]}}}]}
            """));
    }

    /// <summary>
    /// A failed answer keeps its message and its failure details, which the app shows as it shows a failed call.
    /// </summary>
    [Test]
    [EpicRequirement("mcp-app-display")]
    public async Task Attach_FailedAnswer_KeepsItsTextAndItsMetadata()
    {
        // Arrange
        var launch = new CallToolResult();
        var answer = new AppLaunchAnswer("index_catalog", new JsonObject(), new CallToolResult
        {
            IsError = true,
            Content = [new TextContentBlock { Text = "Sign-in required." }],
            Meta = new JsonObject { ["epic/failure"] = new JsonObject { ["code"] = "MOD101" } }
        });

        // Act
        Sut(launch, [answer], s_readAt);

        // Assert
        await Assert.That(Written(launch)).IsEqualTo(Normalized("""
            {"readAt":"2026-12-15T10:30:00+00:00","answers":[{"tool":"index_catalog","arguments":{},
            "result":{"content":[{"type":"text","text":"Sign-in required."}],"isError":true,"_meta":{"epic/failure":{"code":"MOD101"}}}}]}
            """));
    }

    /// <summary>
    /// A successful answer that states metadata keeps it, since only its text repeats its structured content.
    /// </summary>
    [Test]
    [EpicRequirement("mcp-app-display")]
    public async Task Attach_SuccessfulAnswerWithMetadata_KeepsTheMetadata()
    {
        // Arrange
        var launch = new CallToolResult();
        var answer = new AppLaunchAnswer("index_catalog", new JsonObject(), new CallToolResult
        {
            StructuredContent = JsonSerializer.SerializeToElement(new { indexes = Array.Empty<string>() }),
            Content = [new TextContentBlock { Text = "{}" }],
            Meta = new JsonObject { ["epic/page"] = 2 }
        });

        // Act
        Sut(launch, [answer], s_readAt);

        // Assert
        await Assert.That(Written(launch)).IsEqualTo(Normalized("""
            {"readAt":"2026-12-15T10:30:00+00:00","answers":[{"tool":"index_catalog","arguments":{},
            "result":{"content":[],"structuredContent":{"indexes":[]},"_meta":{"epic/page":2}}}]}
            """));
    }

    /// <summary>
    /// An answer without structured content has its text as its only content, so the text stays.
    /// </summary>
    [Test]
    [EpicRequirement("mcp-app-display")]
    public async Task Attach_SuccessfulAnswerWithoutStructuredContent_KeepsItsText()
    {
        // Arrange
        var launch = new CallToolResult();
        var answer = new AppLaunchAnswer("index_fetch", new JsonObject(), new CallToolResult { Content = [new TextContentBlock { Text = "Fetched." }] });

        // Act
        Sut(launch, [answer], s_readAt);

        // Assert
        await Assert.That(Written(launch)).IsEqualTo(Normalized("""
            {"readAt":"2026-12-15T10:30:00+00:00","answers":[{"tool":"index_fetch","arguments":{},
            "result":{"content":[{"type":"text","text":"Fetched."}]}}]}
            """));
    }

    /// <summary>
    /// The moment is written in universal time and to the second, whatever offset and precision the clock of the
    /// installation has.
    /// </summary>
    [Test]
    [EpicRequirement("mcp-app-display")]
    public async Task Attach_MomentWithAnOffsetAndAFraction_WritesItInUniversalTimeToTheSecond()
    {
        // Arrange
        var launch = new CallToolResult();
        var answer = new AppLaunchAnswer("index_catalog", new JsonObject(), new CallToolResult { IsError = true });

        // Act
        Sut(launch, [answer], new DateTimeOffset(2026, 12, 15, 11, 30, 0, 123, 456, TimeSpan.FromHours(1)));

        // Assert
        await Assert.That(launch.Meta![AppLaunchAnswers.MetaKey]!["readAt"]!.ToJsonString()).IsEqualTo("\"2026-12-15T10:30:00+00:00\"");
    }

    /// <summary>
    /// The answers keep the order in which the view makes its reads.
    /// </summary>
    [Test]
    [EpicRequirement("mcp-app-display")]
    public async Task Attach_SeveralAnswers_KeepsTheirOrder()
    {
        // Arrange
        var launch = new CallToolResult();
        AppLaunchAnswer[] answers =
        [
            new("index_catalog", new JsonObject(), new CallToolResult { IsError = true }),
            new("index_dossier_list", new JsonObject(), new CallToolResult { IsError = true })
        ];

        // Act
        Sut(launch, answers, s_readAt);

        // Assert
        JsonArray written = launch.Meta![AppLaunchAnswers.MetaKey]!["answers"]!.AsArray();
        await Assert.That(written.Select(answer => answer!["tool"]!.GetValue<string>()))
            .IsEquivalentTo(["index_catalog", "index_dossier_list"], CollectionOrdering.Matching);
    }

    /// <summary>
    /// What the launch already states in its metadata stays next to the answers.
    /// </summary>
    [Test]
    [EpicRequirement("mcp-app-display")]
    public async Task Attach_LaunchWithMetadata_KeepsTheOtherMembers()
    {
        // Arrange
        var launch = new CallToolResult { Meta = new JsonObject { ["epic/other"] = "kept" } };
        var answer = new AppLaunchAnswer("index_catalog", new JsonObject(), new CallToolResult { IsError = true });

        // Act
        Sut(launch, [answer], s_readAt);

        // Assert
        await Assert.That(launch.Meta!.Select(member => member.Key)).IsEquivalentTo(["epic/other", AppLaunchAnswers.MetaKey], CollectionOrdering.Matching);
    }

    /// <summary>
    /// A launch whose view reads nothing first gains no metadata.
    /// </summary>
    [Test]
    [EpicRequirement("mcp-app-display")]
    public async Task Attach_NoAnswers_LeavesTheLaunchWithoutMetadata()
    {
        // Arrange
        var launch = new CallToolResult();

        // Act
        Sut(launch, [], s_readAt);

        // Assert
        await Assert.That(launch.Meta).IsNull();
    }

    /// <summary>
    /// The arguments of an answer stay usable by their owner after they are written into a launch.
    /// </summary>
    [Test]
    [EpicRequirement("mcp-app-display")]
    public async Task Attach_Answer_LeavesItsArgumentsWithTheirOwner()
    {
        // Arrange
        var arguments = new JsonObject { ["storage"] = "local" };
        var answer = new AppLaunchAnswer("index_catalog", arguments, new CallToolResult { IsError = true });

        // Act
        Sut(new CallToolResult(), [answer], s_readAt);

        // Assert
        await Assert.That(arguments.Parent).IsNull();
    }

    // The written member with its object members in name order, so a comparison does not depend on the order in which a serializer writes them.
    private static string Written(CallToolResult launch) => Normalized(launch.Meta![AppLaunchAnswers.MetaKey]!.ToJsonString());

    private static string Normalized(string json) => Sorted(JsonNode.Parse(json)!).ToJsonString();

    private static JsonNode Sorted(JsonNode node) => node switch
    {
        JsonObject members => new JsonObject(members.OrderBy(member => member.Key, StringComparer.Ordinal)
            .Select(member => KeyValuePair.Create(member.Key, member.Value is null ? null : Sorted(member.Value)))),
        JsonArray items => new JsonArray([.. items.Select(item => item is null ? null : Sorted(item))]),
        _ => node.DeepClone()
    };
}

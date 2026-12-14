using System.Text.Json;
using Epic.ContractTests.ConnectedMode;
using Epic.Index;
using Epic.Index.Domain;
using Epic.Index.Pairing;
using Epic.Mcp;
using Epic.Mcp.Host;
using Epic.Modules.Index.Pairing;
using Epic.Modules.Index.Publishing;
using Epic.Testing;
using ModelContextProtocol.Client;
using ModelContextProtocol.Protocol;

namespace Epic.ContractTests.IndexPublishing;

/// <summary>
/// Verifies the three tools that the Index view calls for the copy of an index on this PC: the JSON the view reads,
/// and that a publish from the view also sends nothing before the person said yes.
/// </summary>
[Property("Boundary", "Contract")]
public sealed class IndexLocalCopyToolTests
{
    private const string CompareTool = "index_local_copy_compare";
    private const string FetchTool = "index_local_copy_fetch";
    private const string PublishTool = "index_local_copy_publish";

    private const string IndexJson = """{ "workspaceId": "71000000-0000-0000-0000-000000000001", "shortKey": "arch" }""";

    private const string FolderStep =
        """{ "kind": "folder", "id": "Decisions", "name": "Decisions", "fate": "done", "reason": null, "previousRevision": null, "revision": null, "folder": null }""";

    private const string DocumentStep =
        """{ "kind": "document", "id": "a1b2c3d4", "name": "adr-0042.md", "fate": "done", "reason": null, "previousRevision": null, "revision": null, "folder": "Decisions" }""";

    private const string DossierStep =
        """
        {
          "kind": "dossier", "id": "72000000-0000-0000-0000-000000000002", "name": "Payment architecture", "fate": "done", "reason": null,
          "previousRevision": "73000000-0000-0000-0000-000000000003", "revision": "74000000-0000-0000-0000-000000000004", "folder": null
        }
        """;

    private const string LeftStep =
        """
        {
          "kind": "document", "id": "e5f6a7b8", "name": "adr-0043.md", "fate": "left",
          "reason": "The host holds another document with that filename in that folder.", "previousRevision": null, "revision": null, "folder": "Decisions"
        }
        """;

    private static string Plan => TransferSamples.Plan().ToText();

    private static object Scope => new { workspaceId = TransferSamples.Workspace, shortKey = TransferSamples.ShortKey };

    // What the view reads after the whole sample plan was sent.
    private static string Sent { get; } = IndexPublishingSession.Compact($$"""
        {
          "index": {{IndexJson}}, "dossierId": null,
          "steps": [ {{FolderStep}}, {{DocumentStep}}, {{DossierStep}}, {{LeftStep}} ],
          "complete": true, "stopped": null, "requiresConfirmation": false, "question": null
        }
        """);

    /// <summary>
    /// A comparison of an index that this PC holds gives each thing its state, the plan, and what a publish would send
    /// and leave.
    /// </summary>
    /// <param name="cancellationToken">Cancels the calls when the test run stops.</param>
    [Test]
    public async Task Compare_ThisPcHoldsTheIndex_ReturnsTheStatesAndThePlan(CancellationToken cancellationToken)
    {
        // Arrange
        var pairing = new ScriptedIndexPairing();
        await using IndexPublishingSession session = await StartAsync(pairing, cancellationToken);

        // Act
        CallToolResult result = await session.CallAsync(CompareTool, Scope, cancellationToken);

        // Assert
        await Assert.That(Json(result)).IsEqualTo(IndexPublishingSession.Compact($$"""
            {
              "index": {{IndexJson}}, "dossierId": null,
              "onThisPc": true, "onTheHost": true, "workspaceOnThisPc": true, "workspaceOnTheHost": true,
              "things": [
                {
                  "kind": "index", "id": "arch", "name": "Architecture", "state": "same",
                  "localRevision": null, "hostRevision": null, "folder": null, "note": null, "clashKey": null, "title": null, "description": null
                },
                {
                  "kind": "document", "id": "e5f6a7b8", "name": "adr-0043.md", "state": "clash",
                  "localRevision": null, "hostRevision": null, "folder": "Decisions",
                  "note": "The host holds another document with that filename in that folder.", "clashKey": "e5f6a7b8",
                  "title": null, "description": null
                },
                {
                  "kind": "dossier", "id": "{{TransferSamples.Dossier}}", "name": "Payment architecture", "state": "localAhead",
                  "localRevision": "{{TransferSamples.Newest}}", "hostRevision": "{{TransferSamples.Earlier}}", "folder": null, "note": null, "clashKey": null,
                  "title": null, "description": null
                }
              ],
              "plan": "publish-v1.plain.{{TransferSamples.Digest}}@{{TransferSamples.IndexAddressText}}",
              "wouldSend": [ {{FolderStep}}, {{DocumentStep}}, {{DossierStep}} ],
              "wouldLeave": [ {{LeftStep}} ]
            }
            """));
        await Assert.That(await SchemaProblemsAsync(session, CompareTool, result, cancellationToken)).IsEmpty();
        await Assert.That(pairing.Calls).IsEquivalentTo(new[] { ScriptedIndexPairing.ComparedWithPlan });
    }

    /// <summary>
    /// When this PC does not hold the index the comparison is returned without a plan, so the view can offer to make
    /// the copy. The two places are read once for it, as for an index that this PC holds.
    /// </summary>
    /// <param name="cancellationToken">Cancels the calls when the test run stops.</param>
    [Test]
    public async Task Compare_OnlyTheHostHoldsTheIndex_ReturnsTheComparisonWithoutAPlan(CancellationToken cancellationToken)
    {
        // Arrange
        var pairing = new ScriptedIndexPairing
        {
            Plan = () => throw new IndexNotFoundException("This PC does not hold the index."),
            Compare = () => TransferSamples.Compare(onThisPc: false)
        };
        await using IndexPublishingSession session = await StartAsync(pairing, cancellationToken);

        // Act
        CallToolResult result = await session.CallAsync(CompareTool, Scope, cancellationToken);

        // Assert
        JsonElement content = result.StructuredContent!.Value;
        await Assert.That((content.GetProperty("onThisPc").GetBoolean(), content.GetProperty("onTheHost").GetBoolean(),
            content.GetProperty("plan").ValueKind, content.GetProperty("wouldSend").GetArrayLength(), content.GetProperty("wouldLeave").GetArrayLength()))
            .IsEqualTo((false, true, JsonValueKind.Null, 0, 0));
        await Assert.That(content.GetProperty("things").EnumerateArray().Select(thing => thing.GetProperty("state").GetString()!).Distinct())
            .IsEquivalentTo(new[] { "onlyOnHost" });
        await Assert.That(await SchemaProblemsAsync(session, CompareTool, result, cancellationToken)).IsEmpty();
        await Assert.That(pairing.Calls).IsEquivalentTo(new[] { ScriptedIndexPairing.ComparedWithPlan });
    }

    /// <summary>
    /// An index that neither place holds is not found.
    /// </summary>
    /// <param name="cancellationToken">Cancels the call when the test run stops.</param>
    [Test]
    public async Task Compare_NeitherPlaceHoldsTheIndex_IsNotFound(CancellationToken cancellationToken)
    {
        // Arrange
        var pairing = new ScriptedIndexPairing
        {
            Plan = () => throw new IndexNotFoundException("This PC does not hold the index."),
            Compare = () => throw new IndexNotFoundException("Neither place holds the index.")
        };
        await using IndexPublishingSession session = await StartAsync(pairing, cancellationToken);

        // Act
        CallToolResult result = await session.CallAsync(CompareTool, Scope, cancellationToken);

        // Assert
        await Assert.That((ConnectedIndexServer.FailureOf(result).Kind, ConnectedIndexServer.MessageOf(result)))
            .IsEqualTo(("NotFound", "Neither place holds the index."));
    }

    /// <summary>
    /// The plan is null when nothing would be sent, and the view still reads what was left and why.
    /// </summary>
    /// <param name="cancellationToken">Cancels the call when the test run stops.</param>
    [Test]
    public async Task Compare_NothingWouldBeSent_HasNoPlan(CancellationToken cancellationToken)
    {
        // Arrange
        await using IndexPublishingSession session = await StartAsync(new() { Plan = () => TransferSamples.Plan([]) }, cancellationToken);

        // Act
        CallToolResult result = await session.CallAsync(CompareTool, Scope, cancellationToken);

        // Assert
        JsonElement content = result.StructuredContent!.Value;
        await Assert.That((content.GetProperty("plan").ValueKind, content.GetProperty("wouldSend").GetArrayLength(), content.GetProperty("wouldLeave").GetArrayLength()))
            .IsEqualTo((JsonValueKind.Null, 0, 1));
    }

    /// <summary>
    /// The view compares and fetches one dossier with the person's choice for it.
    /// </summary>
    /// <param name="cancellationToken">Cancels the calls when the test run stops.</param>
    [Test]
    public async Task CompareAndFetch_OneDossierWithAChoice_PassBothToThePairing(CancellationToken cancellationToken)
    {
        // Arrange
        var pairing = new ScriptedIndexPairing { Plan = () => TransferSamples.Plan(dossierId: TransferSamples.Dossier, publishMine: true) };
        await using IndexPublishingSession session = await StartAsync(pairing, cancellationToken);
        Guid workspaceId = TransferSamples.Workspace;
        string shortKey = TransferSamples.ShortKey;
        Guid dossierId = TransferSamples.Dossier;

        // Act
        CallToolResult compared = await session.CallAsync(CompareTool, new { workspaceId, shortKey, dossierId, publishMine = true }, cancellationToken);
        (IndexDestination Index, Guid? DossierId, bool Choice)? planned = pairing.Scope;
        await session.CallAsync(FetchTool, new { workspaceId, shortKey, dossierId, takeHost = true }, cancellationToken);

        // Assert
        await Assert.That(planned).IsEqualTo((TransferSamples.Destination, (Guid?)dossierId, true));
        await Assert.That(pairing.Scope).IsEqualTo((TransferSamples.Destination, (Guid?)dossierId, true));
        await Assert.That(compared.StructuredContent!.Value.GetProperty("dossierId").GetGuid()).IsEqualTo(dossierId);
        await Assert.That(compared.StructuredContent.Value.GetProperty("plan").GetString()).StartsWith("publish-v1.mine.");
    }

    /// <summary>
    /// A fetch returns every thing with its fate. A run that stopped is a result and no error: it is not complete and
    /// carries the message of what stopped it.
    /// </summary>
    /// <param name="stops">True when the host goes down during the run.</param>
    /// <param name="cancellationToken">Cancels the calls when the test run stops.</param>
    [Test]
    [Arguments(false)]
    [Arguments(true)]
    public async Task Fetch_ARun_ReturnsTheStepsAndWhetherItIsComplete(bool stops, CancellationToken cancellationToken)
    {
        // Arrange
        const string Down = "The host could not be reached.";
        var pairing = new ScriptedIndexPairing
        {
            Fetch = () => TransferSamples.Run([.. TransferSamples.WouldSend, TransferSamples.LeftDocument], stops ? new IndexStorageException(Down) : null)
        };
        await using IndexPublishingSession session = await StartAsync(pairing, cancellationToken);

        // Act
        CallToolResult result = await session.CallAsync(FetchTool, Scope, cancellationToken);

        // Assert
        string stopped = stops
            ? JsonSerializer.Serialize("The transfer stopped before it finished. Check the completed steps before continuing.")
            : "null";
        await Assert.That(Json(result)).IsEqualTo(IndexPublishingSession.Compact($$"""
            {
              "index": {{IndexJson}}, "dossierId": null,
              "steps": [ {{FolderStep}}, {{DocumentStep}}, {{DossierStep}}, {{LeftStep}} ],
              "complete": {{JsonSerializer.Serialize(!stops)}}, "stopped": {{stopped}}, "requiresConfirmation": false, "question": null
            }
            """));
        await Assert.That(await SchemaProblemsAsync(session, FetchTool, result, cancellationToken)).IsEmpty();
    }

    /// <summary>
    /// A thing that was sent and whose answer was lost has a fate of its own, so the view does not show it as left.
    /// </summary>
    /// <param name="cancellationToken">Cancels the calls when the test run stops.</param>
    [Test]
    public async Task Publish_AnswerToAWriteIsLost_ReturnsTheThingAsUnconfirmed(CancellationToken cancellationToken)
    {
        // Arrange
        TransferStep unconfirmed = TransferSamples.OfDocument(TransferFate.Unconfirmed) with { Reason = "The host did not confirm this document." };
        var pairing = new ScriptedIndexPairing
        {
            Publish = (_, _) => TransferSamples.Run([TransferSamples.OfFolder(), unconfirmed, TransferSamples.LeftDocument],
                new IndexCommitUnknownException("The host did not confirm this write.", new IOException()))
        };
        await using IndexPublishingSession session = await StartAsync(pairing, cancellationToken, "accept");

        // Act
        CallToolResult result = await session.CallAsync(PublishTool, new { plan = Plan }, cancellationToken);

        // Assert
        JsonElement content = result.StructuredContent!.Value;
        await Assert.That(string.Join(' ', content.GetProperty("steps").EnumerateArray().Select(step => step.GetProperty("fate").GetString())))
            .IsEqualTo("done unconfirmed left");
        await Assert.That(content.GetProperty("complete").GetBoolean()).IsFalse();
        await Assert.That(content.GetProperty("stopped").GetString()).StartsWith("The answer to the last write was lost");
        await Assert.That(await SchemaProblemsAsync(session, PublishTool, result, cancellationToken)).IsEmpty();
    }

    /// <summary>
    /// A client that can ask puts the question to the person. After the yes the plan is sent and the steps come back.
    /// The view shows them to the person, so no receipt is kept.
    /// </summary>
    /// <param name="protocolVersion">The revision the client connects with.</param>
    /// <param name="cancellationToken">Cancels the calls when the test run stops.</param>
    [Test]
    [Arguments(WorkspaceWire.Handshake)]
    [Arguments(WorkspaceWire.PerRequest)]
    public async Task Publish_PersonSaysYes_SendsThePlanAndReturnsTheSteps(string protocolVersion, CancellationToken cancellationToken)
    {
        // Arrange
        var pairing = new ScriptedIndexPairing();
        var receipts = new InMemoryPublishReceipts();
        await using IndexPublishingSession session = await IndexPublishingSession.StartAsync(pairing, receipts, cancellationToken, "accept", protocolVersion,
            apps: true);

        // Act
        CallToolResult result = await session.CallAsync(PublishTool, new { plan = Plan }, cancellationToken);

        // Assert
        await Assert.That(Json(result)).IsEqualTo(Sent);
        await Assert.That(await SchemaProblemsAsync(session, PublishTool, result, cancellationToken)).IsEmpty();
        await Assert.That(session.Questions).IsEquivalentTo(new[] { PublishQuestion.Of(TransferSamples.Plan()) });
        await Assert.That(pairing.Calls.Count(call => call == ScriptedIndexPairing.Published)).IsEqualTo(1);
        await Assert.That(receipts.Kept).IsEmpty();
    }

    /// <summary>
    /// A client that cannot ask gets the question back and nothing is sent, until the view calls again after the
    /// person agreed in its own dialog.
    /// </summary>
    /// <param name="cancellationToken">Cancels the calls when the test run stops.</param>
    [Test]
    public async Task Publish_ClientCannotAsk_ReturnsTheQuestionUntilTheViewConfirms(CancellationToken cancellationToken)
    {
        // Arrange
        var pairing = new ScriptedIndexPairing();
        await using IndexPublishingSession session = await StartAsync(pairing, cancellationToken);

        // Act
        CallToolResult pending = await session.CallAsync(PublishTool, new { plan = Plan }, cancellationToken);
        bool sentBeforeTheYes = pairing.Calls.Contains(ScriptedIndexPairing.Published);
        CallToolResult confirmed = await session.CallAsync(PublishTool, new { plan = Plan, confirmed = true }, cancellationToken);

        // Assert
        string question = JsonSerializer.Serialize(PublishQuestion.Of(TransferSamples.Plan()));
        await Assert.That(Json(pending)).IsEqualTo(IndexPublishingSession.Compact($$"""
            {
              "index": {{IndexJson}}, "dossierId": null, "steps": [], "complete": false, "stopped": null,
              "requiresConfirmation": true, "question": {{question}}
            }
            """));
        await Assert.That(await SchemaProblemsAsync(session, PublishTool, pending, cancellationToken)).IsEmpty();
        await Assert.That(sentBeforeTheYes).IsFalse();
        await Assert.That(Json(confirmed)).IsEqualTo(Sent);
    }

    /// <summary>
    /// Either place changes after the view got its plan and before the person agreed, in the question of the client or
    /// in the dialog of the view. The plan no longer says what would be sent, so nothing is sent and the view compares
    /// again.
    /// </summary>
    /// <param name="protocolVersion">The revision the client connects with.</param>
    /// <param name="answer">What the person answers the client with, or null for a client that cannot ask.</param>
    /// <param name="cancellationToken">Cancels the calls when the test run stops.</param>
    [Test]
    [EpicRequirement("REQ-C27")]
    [Arguments(WorkspaceWire.Handshake, "accept")]
    [Arguments(WorkspaceWire.PerRequest, "accept")]
    [Arguments(WorkspaceWire.Handshake, null)]
    [Arguments(WorkspaceWire.PerRequest, null)]
    public async Task Publish_EitherPlaceChangesWhileTheQuestionIsOpen_SendsNothing(string protocolVersion, string? answer, CancellationToken cancellationToken)
    {
        // Arrange
        var pairing = new ScriptedIndexPairing();
        bool inTheDialog = false;
        pairing.Plan = () => inTheDialog || pairing.Calls.Contains(ScriptedIndexPairing.Asked)
            ? TransferSamples.Plan(digest: new string('B', 64))
            : TransferSamples.Plan();
        await using IndexPublishingSession session = await IndexPublishingSession.StartAsync(pairing, new InMemoryPublishReceipts(), cancellationToken,
            answer, protocolVersion, apps: true);

        // Act
        CallToolResult result = await session.CallAsync(PublishTool, new { plan = Plan }, cancellationToken);
        if (answer is null)
        {
            inTheDialog = true;
            result = await session.CallAsync(PublishTool, new { plan = Plan, confirmed = true }, cancellationToken);
        }

        // Assert
        (string? kind, _, string? writeOutcome) = ConnectedIndexServer.FailureOf(result);
        await Assert.That((kind, writeOutcome)).IsEqualTo(("Validation", "Rejected"));
        await Assert.That(ConnectedIndexServer.MessageOf(result)).Contains("compare again", StringComparison.OrdinalIgnoreCase);
        await Assert.That(pairing.Calls).DoesNotContain(ScriptedIndexPairing.Published);
    }

    /// <summary>
    /// When the client can ask, the person's no holds against a view that claims the yes.
    /// </summary>
    /// <param name="cancellationToken">Cancels the call when the test run stops.</param>
    [Test]
    public async Task Publish_PersonSaysNoWhileTheViewClaimsTheYes_SendsNothing(CancellationToken cancellationToken)
    {
        // Arrange
        var pairing = new ScriptedIndexPairing();
        await using IndexPublishingSession session = await StartAsync(pairing, cancellationToken, "decline");

        // Act
        CallToolResult result = await session.CallAsync(PublishTool, new { plan = Plan, confirmed = true }, cancellationToken);

        // Assert
        (string? kind, _, string? writeOutcome) = ConnectedIndexServer.FailureOf(result);
        await Assert.That((kind, writeOutcome)).IsEqualTo(("Forbidden", "Rejected"));
        await Assert.That(pairing.Calls).DoesNotContain(ScriptedIndexPairing.Published);
    }

    /// <summary>
    /// A text that is no plan, and a plan that no longer holds, are refused with the member that tells the view to
    /// compare again. The words say so to a person. Nobody is asked.
    /// </summary>
    /// <param name="changed">True for a plan that no longer holds.</param>
    /// <param name="cancellationToken">Cancels the call when the test run stops.</param>
    [Test]
    [Arguments(true)]
    [Arguments(false)]
    public async Task Publish_APlanThatDoesNotHold_IsRefusedAsAboutThePlan(bool changed, CancellationToken cancellationToken)
    {
        // Arrange
        var pairing = new ScriptedIndexPairing { Plan = () => TransferSamples.Plan(digest: new string('B', 64)) };
        await using IndexPublishingSession session = await StartAsync(pairing, cancellationToken, "accept");

        // Act
        CallToolResult result = await session.CallAsync(PublishTool, new { plan = changed ? Plan : "publish everything", confirmed = true }, cancellationToken);

        // Assert
        (string? kind, _, string? writeOutcome) = ConnectedIndexServer.FailureOf(result);
        await Assert.That((kind, writeOutcome, session.Questions.Count)).IsEqualTo(("Validation", "Rejected", 0));
        await Assert.That(IndexPublishingSession.MemberOf(result)).IsEqualTo("plan");
        await Assert.That(ConnectedIndexServer.MessageOf(result)).Contains("compare again", StringComparison.OrdinalIgnoreCase);
        await Assert.That(pairing.Calls).DoesNotContain(ScriptedIndexPairing.Published);
    }

    /// <summary>
    /// A host can word a refusal like one of local Epic. It carries no member, so the view does not take the host's
    /// words for a missing connection or for a plan that no longer holds.
    /// </summary>
    /// <param name="refusal">How the refusal of the host reaches the tool.</param>
    /// <param name="kind">The failure kind in the metadata.</param>
    /// <param name="cancellationToken">Cancels the calls when the test run stops.</param>
    [Test]
    [Arguments("denied", "Forbidden")]
    [Arguments("invalid", "Validation")]
    [Arguments("missing", "NotFound")]
    [Arguments("failed", "Unavailable")]
    public async Task CompareAndPublish_TheHostRefusesInTheWordsOfLocalEpic_NameNoMember(string refusal, string kind, CancellationToken cancellationToken)
    {
        // Arrange
        const string Words = "This installation is not connected to a host. Compare again.";
        Exception failure = refusal switch
        {
            "denied" => new IndexAccessDeniedException($"The host refused this operation: {Words}"),
            "invalid" => new IndexRuleException(Words),
            "missing" => new IndexNotFoundException(Words),
            _ => new IndexStorageException(Words)
        };
        var pairing = new ScriptedIndexPairing { Plan = () => throw failure, Compare = () => throw failure };
        await using IndexPublishingSession session = await StartAsync(pairing, cancellationToken, "accept");

        // Act
        CallToolResult compared = await session.CallAsync(CompareTool, Scope, cancellationToken);
        CallToolResult published = await session.CallAsync(PublishTool, new { plan = Plan }, cancellationToken);

        // Assert
        await Assert.That((ConnectedIndexServer.FailureOf(compared).Kind, ConnectedIndexServer.FailureOf(published).Kind)).IsEqualTo((kind, kind));
        await Assert.That((IndexPublishingSession.MemberOf(compared), IndexPublishingSession.MemberOf(published))).IsEqualTo(((string?)null, (string?)null));
    }

    /// <summary>
    /// A comparison hands out no plan when nothing would be sent. When such a plan arrives all the same, nobody is
    /// asked and nothing runs.
    /// </summary>
    /// <param name="cancellationToken">Cancels the call when the test run stops.</param>
    [Test]
    public async Task Publish_NothingWouldBeSent_ReturnsWhatWasLeftWithoutAsking(CancellationToken cancellationToken)
    {
        // Arrange
        var pairing = new ScriptedIndexPairing { Plan = () => TransferSamples.Plan([]) };
        await using IndexPublishingSession session = await StartAsync(pairing, cancellationToken, "accept");

        // Act
        CallToolResult result = await session.CallAsync(PublishTool, new { plan = Plan }, cancellationToken);

        // Assert
        await Assert.That(Json(result)).IsEqualTo(IndexPublishingSession.Compact($$"""
            {
              "index": {{IndexJson}}, "dossierId": null, "steps": [ {{LeftStep}} ], "complete": true, "stopped": null,
              "requiresConfirmation": false, "question": null
            }
            """));
        await Assert.That(pairing.Calls).IsEquivalentTo(new[] { ScriptedIndexPairing.Planned });
    }

    /// <summary>
    /// An installation that leaves out one of the three permissions of a publish refuses the view as well, before
    /// either place is read and before the person is asked.
    /// </summary>
    /// <param name="allowed">The actions that the installation allows.</param>
    /// <param name="cancellationToken">Cancels the call when the test run stops.</param>
    [Test]
    [Arguments("index.read,index.write")]
    [Arguments("index.read,index.share")]
    [Arguments("index.write,index.share")]
    public async Task Publish_WithoutOneOfItsPermissions_IsForbiddenBeforeAnybodyIsAsked(string allowed, CancellationToken cancellationToken)
    {
        // Arrange
        var pairing = new ScriptedIndexPairing();
        await using IndexPublishingSession session = await IndexPublishingSession.StartAsync(pairing, new InMemoryPublishReceipts(), cancellationToken,
            "accept", apps: true, authorization: new CapabilityAuthorization(allowed));

        // Act
        CallToolResult result = await session.CallAsync(PublishTool, new { plan = Plan, confirmed = true }, cancellationToken);

        // Assert
        await Assert.That(ConnectedIndexServer.FailureOf(result).Kind).IsEqualTo("Forbidden");
        await Assert.That((pairing.Calls.Count, session.Questions.Count)).IsEqualTo((0, 0));
    }

    /// <summary>
    /// A client without MCP Apps support, which hands every listed tool to its model, is neither offered the tools of
    /// the view nor allowed to call the publish. So a model cannot claim the person's yes.
    /// </summary>
    /// <param name="cancellationToken">Cancels the calls when the test run stops.</param>
    [Test]
    public async Task Publish_ClientWithoutApps_IsNeitherListedNorCallable(CancellationToken cancellationToken)
    {
        // Arrange
        var pairing = new ScriptedIndexPairing();
        await using IndexPublishingSession session = await IndexPublishingSession.StartAsync(pairing, new InMemoryPublishReceipts(), cancellationToken);

        // Act
        IList<McpClientTool> listed = await session.Client.ListToolsAsync(cancellationToken: cancellationToken);
        CallToolResult result = await session.CallAsync(PublishTool, new { plan = Plan, confirmed = true }, cancellationToken);

        // Assert
        await Assert.That(listed.Select(tool => tool.Name).Where(ToolSurface.NeedAHost.Contains)).IsEmpty();
        await Assert.That((result.IsError, ToolResults.WriteOutcomeOf(result))).IsEqualTo((true, WriteOutcome.Rejected));
        await Assert.That(pairing.Calls).IsEmpty();
    }

    private static Task<IndexPublishingSession> StartAsync(ScriptedIndexPairing pairing, CancellationToken cancellationToken, string? answer = null) =>
        IndexPublishingSession.StartAsync(pairing, new InMemoryPublishReceipts(), cancellationToken, answer, apps: true);

    private static string Json(CallToolResult result) => IndexPublishingSession.Compact(result.StructuredContent!.Value.GetRawText());

    // Where a result differs from the output schema that its tool declares to the view.
    private static async Task<IReadOnlyList<string>> SchemaProblemsAsync(IndexPublishingSession session, string tool, CallToolResult result,
        CancellationToken cancellationToken)
    {
        IList<McpClientTool> tools = await session.Client.ListToolsAsync(cancellationToken: cancellationToken);
        return ToolSurface.ResultProblems(tools.Single(listed => listed.Name == tool).ProtocolTool, result);
    }
}
